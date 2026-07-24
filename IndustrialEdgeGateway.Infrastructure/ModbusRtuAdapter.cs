using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Modbus.Device;
using IndustrialEdgeGateway.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace IndustrialEdgeGateway.Infrastructure.Adapters;

public class ModbusRtuAdapter : IDeviceAdapter, IDisposable
{
    private SerialPort? _serialPort;
    private IModbusSerialMaster? _modbusMaster;
    private readonly string _portName;
    private readonly int _baudRate;
    private readonly byte _slaveId;
    private readonly string _machineId;
    private readonly ILogger<ModbusRtuAdapter> _logger;
    private readonly List<string> _monitoredAddresses = new();

    public ModbusRtuAdapter(string portName, int baudRate, byte slaveId, ILogger<ModbusRtuAdapter> logger, string machineId = "")
    {
        _portName = portName;
        _baudRate = baudRate;
        _slaveId = slaveId;
        _logger = logger;
        _machineId = machineId;
    }

    public void SetMonitoredAddresses(IEnumerable<string> addresses)
    {
        _monitoredAddresses.Clear();
        _monitoredAddresses.AddRange(addresses);
    }

    private (bool isCoil, ushort address, string suffix)? ParseAddress(string addr)
    {
        if (string.IsNullOrWhiteSpace(addr)) return null;

        string cleanAddr = addr.Trim().ToUpper();
        string suffix = "U";
        
        if (cleanAddr.Contains('.'))
        {
            var parts = cleanAddr.Split('.');
            cleanAddr = parts[0];
            suffix = parts[1];
        }

        bool isCoil = cleanAddr.StartsWith("M");
        bool isReg = cleanAddr.StartsWith("D");
        string numericPart = (isCoil || isReg) ? cleanAddr.Substring(1) : cleanAddr;

        if (ushort.TryParse(numericPart, out ushort val))
        {
            return (isCoil, val, suffix);
        }

        return null;
    }

    public async Task<Dictionary<string, object>> ReadAllAsync(CancellationToken ct)
    {
        var results = new Dictionary<string, object>();

        if (_serialPort == null || !_serialPort.IsOpen)
        {
            try
            {
                _serialPort = new SerialPort(_portName, _baudRate, Parity.None, 8, StopBits.One);
                _serialPort.ReadTimeout = 1000;
                _serialPort.WriteTimeout = 1000;
                _serialPort.Open();
                _modbusMaster = ModbusSerialMaster.CreateRtu(_serialPort);
                _logger.LogInformation("[{MachineId}] Opened Serial Port {Port} at {Baud} for Modbus RTU", _machineId, _portName, _baudRate);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("[{MachineId}] Failed to open Serial Port: {Msg}", _machineId, ex.Message);
                return results;
            }
        }

        var mAddresses = new List<ushort>();
        var dAddresses = new List<ushort>();
        var rawToParsed = new Dictionary<string, (bool isCoil, ushort address, string suffix)>();

        foreach (var raw in _monitoredAddresses)
        {
            var parsed = ParseAddress(raw);
            if (parsed.HasValue)
            {
                rawToParsed[raw] = parsed.Value;
                if (parsed.Value.isCoil)
                {
                    mAddresses.Add(parsed.Value.address);
                }
                else
                {
                    dAddresses.Add(parsed.Value.address);
                    if (parsed.Value.suffix == "F" || parsed.Value.suffix == "D" || parsed.Value.suffix == "L")
                    {
                        dAddresses.Add((ushort)(parsed.Value.address + 1));
                    }
                }
            }
        }

        // Read M Coils in blocks
        await ReadInBlocksAsync(mAddresses.Distinct().OrderBy(a => a).ToList(), true, results, rawToParsed);

        // Read D Registers in blocks
        await ReadInBlocksAsync(dAddresses.Distinct().OrderBy(a => a).ToList(), false, results, rawToParsed);

        return results;
    }

    private async Task ReadInBlocksAsync(List<ushort> addresses, bool isCoil, Dictionary<string, object> results, Dictionary<string, (bool isCoil, ushort address, string suffix)> rawToParsed)
    {
        if (!addresses.Any() || _modbusMaster == null) return;

        int i = 0;
        while (i < addresses.Count)
        {
            ushort start = addresses[i];
            ushort end = start;
            int count = 1;

            while (i + count < addresses.Count && addresses[i + count] - start < 32) 
            {
                end = addresses[i + count];
                count++;
            }

            try
            {
                ushort length = (ushort)(end - start + 1);
                if (isCoil)
                {
                    bool[] data = await Task.Run(() => _modbusMaster.ReadCoils(_slaveId, start, length));
                    foreach (var kvp in rawToParsed.Where(x => x.Value.isCoil && x.Value.address >= start && x.Value.address <= end))
                    {
                        results[kvp.Key] = data[kvp.Value.address - start];
                    }
                }
                else
                {
                    ushort[] data = await Task.Run(() => _modbusMaster.ReadHoldingRegisters(_slaveId, start, length));
                    foreach (var kvp in rawToParsed.Where(x => !x.Value.isCoil && x.Value.address >= start && x.Value.address <= end))
                    {
                        var p = kvp.Value;
                        int relativeIdx = p.address - start;
                        
                        if (relativeIdx >= 0 && relativeIdx < data.Length)
                        {
                            if (p.suffix == "F") // Float
                            {
                                if (relativeIdx + 1 < data.Length)
                                {
                                    byte[] bytes = new byte[4];
                                    bytes[0] = (byte)(data[relativeIdx] & 0xFF);
                                    bytes[1] = (byte)((data[relativeIdx] >> 8) & 0xFF);
                                    bytes[2] = (byte)(data[relativeIdx + 1] & 0xFF);
                                    bytes[3] = (byte)((data[relativeIdx + 1] >> 8) & 0xFF);
                                    results[kvp.Key] = BitConverter.ToSingle(bytes, 0);
                                }
                            }
                            else if (p.suffix == "D") // DWORD
                            {
                                if (relativeIdx + 1 < data.Length)
                                {
                                    uint val = (uint)((data[relativeIdx + 1] << 16) | data[relativeIdx]);
                                    results[kvp.Key] = val;
                                }
                            }
                            else if (p.suffix == "S") // Signed 16-bit
                            {
                                results[kvp.Key] = (short)data[relativeIdx];
                            }
                            else // Default: Unsigned 16-bit
                            {
                                results[kvp.Key] = (int)data[relativeIdx];
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogTrace("RTU Block read error: {Msg}", ex.Message);
            }

            i += count;
        }
    }

    public async Task<bool> WriteAsync(string address, object value, CancellationToken ct)
    {
        if (_modbusMaster == null || _serialPort == null || !_serialPort.IsOpen) return false;

        try
        {
            if (address.StartsWith("M", StringComparison.OrdinalIgnoreCase))
            {
                if (ushort.TryParse(address.Substring(1), out ushort index))
                {
                    bool val = Convert.ToBoolean(value);
                    await Task.Run(() => _modbusMaster.WriteSingleCoil(_slaveId, index, val));
                    return true;
                }
            }
            else if (address.StartsWith("D", StringComparison.OrdinalIgnoreCase))
            {
                if (ushort.TryParse(address.Substring(1), out ushort index))
                {
                    ushort val = Convert.ToUInt16(value);
                    await Task.Run(() => _modbusMaster.WriteSingleRegister(_slaveId, index, val));
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError("[{MachineId}] Modbus RTU write error for {Addr}: {Msg}", _machineId, address, ex.Message);
        }

        return false;
    }

    public void Dispose()
    {
        _modbusMaster?.Dispose();
        if (_serialPort != null)
        {
            if (_serialPort.IsOpen) _serialPort.Close();
            _serialPort.Dispose();
        }
    }
}

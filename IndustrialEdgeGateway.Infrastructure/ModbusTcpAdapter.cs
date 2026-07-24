using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Modbus.Device;
using IndustrialEdgeGateway.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace IndustrialEdgeGateway.Infrastructure.Adapters;

public class ModbusTcpAdapter : IDeviceAdapter, IDisposable
{
    private TcpClient? _tcpClient;
    private ModbusIpMaster? _modbusMaster;
    private readonly string _host;
    private readonly int _port;
    private readonly byte _slaveId;
    private readonly string _machineId;
    private readonly ILogger<ModbusTcpAdapter> _logger;
    private readonly List<string> _monitoredAddresses = new();

    public ModbusTcpAdapter(string host, int port, byte slaveId, ILogger<ModbusTcpAdapter> logger, string machineId = "")
    {
        _host = host;
        _port = port;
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
        string suffix = "U"; // Default: Unsigned 16-bit
        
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
            // Standard Modbus 5-digit addressing (e.g., 40001, 00001)
            if (val >= 40001 && val <= 49999) return (false, (ushort)(val - 40001), suffix);
            if (val >= 1 && val <= 9999 && !isReg && !isCoil) return (true, (ushort)(val - 1), suffix);
            
            // Prefix-based addressing (e.g., M10, D100)
            if (isCoil) return (true, val, suffix);
            if (isReg) return (false, val, suffix);

            // Default fallback
            return (false, val, suffix);
        }

        return null;
    }

    public async Task<Dictionary<string, object>> ReadAllAsync(CancellationToken ct)
    {
        var results = new Dictionary<string, object>();

        if (_tcpClient == null || !_tcpClient.Connected)
        {
            try
            {
                _tcpClient = new TcpClient(_host, _port);
                _modbusMaster = ModbusIpMaster.CreateIp(_tcpClient);
                _logger.LogInformation("[{MachineId}] Connected to Modbus TCP Server at {Host}:{Port} (Slave ID: {SlaveId})", _machineId, _host, _port, _slaveId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("[{MachineId}] Failed to connect to Modbus Server {Host}:{Port}: {Msg}", _machineId, _host, _port, ex.Message);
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
                    // For 32-bit types (FLOAT/DWORD), we need to read two registers
                    if (parsed.Value.suffix == "F" || parsed.Value.suffix == "D")
                    {
                        dAddresses.Add((ushort)(parsed.Value.address + 1));
                    }
                    else if (parsed.Value.suffix.StartsWith("L") || parsed.Value.suffix.StartsWith("A"))
                    {
                        if (int.TryParse(parsed.Value.suffix.Substring(1), out int len))
                        {
                            for (int j = 1; j < len; j++)
                            {
                                dAddresses.Add((ushort)(parsed.Value.address + j));
                            }
                        }
                    }
                }
            }
        }

        // Read Coils
        if (mAddresses.Any())
            await ReadInBlocksAsync(mAddresses.Distinct().OrderBy(a => a).ToList(), true, results, rawToParsed);

        // Read Holding Registers
        if (dAddresses.Any())
            await ReadInBlocksAsync(dAddresses.Distinct().OrderBy(a => a).ToList(), false, results, rawToParsed);

        return results;
    }

    private async Task ReadInBlocksAsync(List<ushort> addresses, bool isCoil, Dictionary<string, object> results, Dictionary<string, (bool isCoil, ushort address, string suffix)> rawToParsed)
    {
        if (!addresses.Any()) return;

        int i = 0;
        while (i < addresses.Count)
        {
            ushort start = addresses[i];
            ushort end = start;
            int count = 1;

            while (i + count < addresses.Count && addresses[i + count] - start < 100)
            {
                end = addresses[i + count];
                count++;
            }

            try
            {
                ushort length = (ushort)(end - start + 1);
                if (isCoil)
                {
                    bool[] data = await _modbusMaster!.ReadCoilsAsync(_slaveId, start, length);
                    foreach (var kvp in rawToParsed.Where(x => x.Value.isCoil && x.Value.address >= start && x.Value.address <= end))
                    {
                        results[kvp.Key] = data[kvp.Value.address - start];
                    }
                }
                else
                {
                    // 讀取 Holding Registers
                    ushort[] data = await _modbusMaster!.ReadHoldingRegistersAsync(_slaveId, start, length);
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
                            else if (p.suffix == "D") // DWORD (UInt32)
                            {
                                if (relativeIdx + 1 < data.Length)
                                {
                                    uint val = (uint)((data[relativeIdx + 1] << 16) | data[relativeIdx]);
                                    results[kvp.Key] = val;
                                }
                            }
                            else if (p.suffix.StartsWith("L")) // Length Array
                            {
                                if (int.TryParse(p.suffix.Substring(1), out int len))
                                {
                                    if (relativeIdx + len <= data.Length)
                                    {
                                        int[] vals = new int[len];
                                        for (int j = 0; j < len; j++)
                                        {
                                            vals[j] = data[relativeIdx + j];
                                        }
                                        results[kvp.Key] = vals;
                                    }
                                }
                            }
                            else if (p.suffix.StartsWith("A")) // ASCII String
                            {
                                if (int.TryParse(p.suffix.Substring(1), out int len))
                                {
                                    if (relativeIdx + len <= data.Length)
                                    {
                                        byte[] bytes = new byte[len * 2];
                                        for (int j = 0; j < len; j++)
                                        {
                                            // Swapping byte order for standard PLC ASCII (High Byte first)
                                            bytes[j * 2] = (byte)((data[relativeIdx + j] >> 8) & 0xFF);
                                            bytes[j * 2 + 1] = (byte)(data[relativeIdx + j] & 0xFF);
                                        }
                                        results[kvp.Key] = System.Text.Encoding.ASCII.GetString(bytes).TrimEnd('\0', ' ');
                                    }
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
                string type = isCoil ? "Coils" : "Registers";
                _logger.LogWarning("[{MachineId}] Modbus Block Read Error ({Type}) at Address {Start}, Length {Len}: {Msg}", _machineId, type, start, (end - start + 1), ex.Message);
                
                // 如果通訊異常，強制斷開以觸發重連
                if (ex is System.IO.IOException || ex is SocketException)
                {
                    _tcpClient?.Close();
                    _tcpClient = null;
                    break; 
                }
            }

            i += count;
        }
    }

    public async Task<bool> WriteAsync(string address, object value, CancellationToken ct)
    {
        if (_modbusMaster == null || !_tcpClient!.Connected) return false;

        var parsed = ParseAddress(address);
        if (!parsed.HasValue) return false;

        try
        {
            if (parsed.Value.isCoil)
            {
                bool val = Convert.ToBoolean(value);
                await _modbusMaster.WriteSingleCoilAsync(_slaveId, parsed.Value.address, val);
            }
            else
            {
                ushort val = Convert.ToUInt16(value);
                await _modbusMaster.WriteSingleRegisterAsync(_slaveId, parsed.Value.address, val);
            }
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError("[{MachineId}] Modbus write error for {Addr}: {Msg}", _machineId, address, ex.Message);
            return false;
        }
    }

    public void Dispose()
    {
        _modbusMaster?.Dispose();
        _tcpClient?.Dispose();
    }
}

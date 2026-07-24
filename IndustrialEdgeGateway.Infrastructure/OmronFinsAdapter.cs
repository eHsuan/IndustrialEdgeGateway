using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace IndustrialEdgeGateway.Infrastructure.Adapters;

/// <summary>
/// Simplified Omron FINS over UDP Adapter
/// Default Port: 9600
/// </summary>
public class OmronFinsAdapter : IDeviceAdapter, IDisposable
{
    private UdpClient? _udpClient;
    private readonly string _host;
    private readonly int _port;
    private readonly byte _plcNode; // PLC Node Address (last octet of IP by default)
    private readonly byte _pcNode;  // Local PC Node Address
    private readonly string _machineId;
    private readonly ILogger<OmronFinsAdapter> _logger;
    private readonly List<string> _monitoredAddresses = new();

    public OmronFinsAdapter(string host, int port, byte pcNode, ILogger<OmronFinsAdapter> logger, string machineId = "")
    {
        _host = host;
        _port = port;
        _pcNode = pcNode;
        _logger = logger;
        _machineId = machineId;

        // Try to guess PLC Node from IP address (Omron default behavior)
        if (IPAddress.TryParse(host, out var ip))
        {
            var bytes = ip.GetAddressBytes();
            _plcNode = bytes[^1];
        }
        else
        {
            _plcNode = 1;
        }
    }

    public void SetMonitoredAddresses(IEnumerable<string> addresses)
    {
        _monitoredAddresses.Clear();
        _monitoredAddresses.AddRange(addresses);
    }

    public async Task<Dictionary<string, object>> ReadAllAsync(CancellationToken ct)
    {
        var results = new Dictionary<string, object>();

        if (_udpClient == null)
        {
            try
            {
                _udpClient = new UdpClient();
                _udpClient.Connect(_host, _port);
                _logger.LogInformation("[{MachineId}] Connected to Omron PLC (FINS/UDP) at {Host}:{Port}", _machineId, _host, _port);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("[{MachineId}] Failed to initialize Omron UDP: {Msg}", _machineId, ex.Message);
                return results;
            }
        }

        foreach (var addr in _monitoredAddresses)
        {
            try
            {
                string cleanAddr = addr.Split('.')[0];
                string suffix = addr.Contains('.') ? addr.Split('.')[1].ToUpper() : "U";

                byte areaCode = 0x82; // Default DM
                int index = 0;

                if (cleanAddr.StartsWith("D", StringComparison.OrdinalIgnoreCase))
                {
                    areaCode = 0x82;
                    index = int.Parse(cleanAddr.Substring(1));
                }
                else if (cleanAddr.StartsWith("CIO", StringComparison.OrdinalIgnoreCase))
                {
                    areaCode = 0xB0;
                    index = int.Parse(cleanAddr.Substring(3));
                }
                else if (cleanAddr.StartsWith("W", StringComparison.OrdinalIgnoreCase))
                {
                    areaCode = 0xB1;
                    index = int.Parse(cleanAddr.Substring(1));
                }
                else continue;

                if (suffix == "F") // Float
                {
                    var words = await ReadWordsAsync(areaCode, index, 2);
                    if (words.Length == 2)
                    {
                        byte[] bytes = new byte[4];
                        bytes[0] = (byte)(words[0] & 0xFF);
                        bytes[1] = (byte)((words[0] >> 8) & 0xFF);
                        bytes[2] = (byte)(words[1] & 0xFF);
                        bytes[3] = (byte)((words[1] >> 8) & 0xFF);
                        results[addr] = BitConverter.ToSingle(bytes, 0);
                    }
                }
                else if (suffix == "D") // DWORD
                {
                    var words = await ReadWordsAsync(areaCode, index, 2);
                    if (words.Length == 2)
                    {
                        results[addr] = (uint)((words[1] << 16) | words[0]);
                    }
                }
                else
                {
                    results[addr] = await ReadWordAsync(areaCode, index);
                }
            }
            catch { /* Skip error items */ }
        }

        return results;
    }

    private async Task<int> ReadWordAsync(byte areaCode, int address)
    {
        var words = await ReadWordsAsync(areaCode, address, 1);
        return words.Length > 0 ? words[0] : 0;
    }

    private async Task<int[]> ReadWordsAsync(byte areaCode, int address, ushort count)
    {
        // FINS Header + Command
        // [ICF][RSV][GCT][DNA][DA1][DA2][SNA][SA1][SA2][SID][MC][SC][Area][Address(3 bytes)][Count(2 bytes)]
        byte[] command = new byte[20];
        command[0] = 0x80; // ICF: 10000000 (Requires reply)
        command[1] = 0x00; // RSV
        command[2] = 0x02; // GCT (Gate Count)
        command[3] = 0x00; // DNA (Dest Network)
        command[4] = _plcNode; // DA1 (Dest Node)
        command[5] = 0x00; // DA2 (Dest Unit)
        command[6] = 0x00; // SNA (Source Network)
        command[7] = _pcNode;  // SA1 (Source Node)
        command[8] = 0x00; // SA2 (Source Unit)
        command[9] = 0x01; // SID (Service ID)
        
        // Command Code: 01 01 (Memory Area Read)
        command[10] = 0x01; 
        command[11] = 0x01;

        // Area Code
        command[12] = areaCode;

        // Beginning Address (3 bytes)
        command[13] = (byte)((address >> 8) & 0xFF);
        command[14] = (byte)(address & 0xFF);
        command[15] = 0x00; // Bit address (always 0 for Word read)

        // Number of Items (2 bytes)
        command[16] = (byte)((count >> 8) & 0xFF);
        command[17] = (byte)(count & 0xFF);

        await _udpClient!.SendAsync(command, command.Length);
        
        var receiveTask = _udpClient.ReceiveAsync();
        if (await Task.WhenAny(receiveTask, Task.Delay(1000)) == receiveTask)
        {
            var response = receiveTask.Result.Buffer;
            // FINS Response Data starts at index 14
            // Response format: [Header(10)][Command(2)][EndCode(2)][Data...]
            if (response.Length >= 14 + (count * 2) && response[12] == 0x00 && response[13] == 0x00) // EndCode 0000 means OK
            {
                int[] results = new int[count];
                for (int i = 0; i < count; i++)
                {
                    results[i] = (response[14 + (i * 2)] << 8) | response[15 + (i * 2)];
                }
                return results;
            }
        }
        
        return Array.Empty<int>();
    }

    public async Task<bool> WriteAsync(string address, object value, CancellationToken ct)
    {
        if (_udpClient == null)
        {
            _logger.LogWarning("[{MachineId}] [FINS WRITE] Not connected, cannot write {Value} to {Addr}", _machineId, value, address);
            return false;
        }

        try
        {
            string cleanAddr = address.Split('.')[0];
            byte areaCode;
            int index;

            if (cleanAddr.StartsWith("D", StringComparison.OrdinalIgnoreCase))
            {
                areaCode = 0x82;
                index = int.Parse(cleanAddr.Substring(1));
            }
            else if (cleanAddr.StartsWith("CIO", StringComparison.OrdinalIgnoreCase))
            {
                areaCode = 0xB0;
                index = int.Parse(cleanAddr.Substring(3));
            }
            else if (cleanAddr.StartsWith("W", StringComparison.OrdinalIgnoreCase))
            {
                areaCode = 0xB1;
                index = int.Parse(cleanAddr.Substring(1));
            }
            else
            {
                _logger.LogWarning("[{MachineId}] [FINS WRITE] Unsupported address: {Addr}", _machineId, address);
                return false;
            }

            bool success = await WriteWordAsync(areaCode, index, Convert.ToUInt16(value));
            _logger.LogInformation("[{MachineId}] [FINS WRITE] {Result} writing {Value} to {Addr}", _machineId, success ? "Success" : "Failed", value, address);
            return success;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[{MachineId}] [FINS WRITE] Error writing {Value} to {Addr}", _machineId, value, address);
            return false;
        }
    }

    private async Task<bool> WriteWordAsync(byte areaCode, int address, ushort value)
    {
        // FINS Header + Command (Memory Area Write = 01 02) + Area/Address/Count + Data
        byte[] command = new byte[20];
        command[0] = 0x80; // ICF: Requires reply
        command[2] = 0x02; // GCT
        command[4] = _plcNode;
        command[7] = _pcNode;
        command[9] = 0x01; // SID

        command[10] = 0x01;
        command[11] = 0x02; // Command Code: Memory Area Write

        command[12] = areaCode;
        command[13] = (byte)((address >> 8) & 0xFF);
        command[14] = (byte)(address & 0xFF);
        command[15] = 0x00; // Bit address (always 0 for word write)

        command[16] = 0x00;
        command[17] = 0x01; // Number of Items = 1

        command[18] = (byte)((value >> 8) & 0xFF);
        command[19] = (byte)(value & 0xFF);

        await _udpClient!.SendAsync(command, command.Length);

        var receiveTask = _udpClient.ReceiveAsync();
        if (await Task.WhenAny(receiveTask, Task.Delay(1000)) == receiveTask)
        {
            var response = receiveTask.Result.Buffer;
            // Response format: [Header(10)][Command(2)][EndCode(2)]
            return response.Length >= 14 && response[12] == 0x00 && response[13] == 0x00;
        }

        return false;
    }

    public void Dispose()
    {
        _udpClient?.Dispose();
    }
}

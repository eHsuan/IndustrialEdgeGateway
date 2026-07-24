using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace IndustrialEdgeGateway.Infrastructure.Adapters;

/// <summary>
/// Simplified Mitsubishi MC Protocol (3E Frame) Adapter
/// </summary>
public class McProtocolAdapter : IDeviceAdapter, IDisposable
{
    private TcpClient? _client;
    private NetworkStream? _stream;
    private readonly string _host;
    private readonly int _port;
    private readonly string _machineId;
    private readonly ILogger<McProtocolAdapter> _logger;
    private readonly List<string> _monitoredAddresses = new();
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public McProtocolAdapter(string host, int port, ILogger<McProtocolAdapter> logger, string machineId = "")
    {
        _host = host;
        _port = port;
        _logger = logger;
        _machineId = machineId;
    }

    public void SetMonitoredAddresses(IEnumerable<string> addresses)
    {
        _monitoredAddresses.Clear();
        _monitoredAddresses.AddRange(addresses);
    }

    public async Task<Dictionary<string, object>> ReadAllAsync(CancellationToken ct)
    {
        var results = new Dictionary<string, object>();

        await _syncLock.WaitAsync(ct);
        try
        {
            if (_client == null || !_client.Connected)
            {
                try
                {
                    _client?.Dispose();
                    _client = new TcpClient();
                    await _client.ConnectAsync(_host, _port, ct);
                    _stream = _client.GetStream();
                    _stream.ReadTimeout = 2000;
                    _stream.WriteTimeout = 2000;
                    _logger.LogInformation("[{MachineId}] Connected to Mitsubishi PLC (MC Protocol) at {Host}:{Port}", _machineId, _host, _port);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("[{MachineId}] Failed to connect to MC Protocol Server: {Msg}", _machineId, ex.Message);
                    return results;
                }
            }

            foreach (var addr in _monitoredAddresses)
            {
                if (string.IsNullOrWhiteSpace(addr)) continue;
                try
                {
                    string cleanAddr = addr.Split('.')[0]; // 移除後綴進行索引解析
                    string suffix = addr.Contains('.') ? addr.Split('.')[1].ToUpper() : "U"; // 預設為 Unsigned

                    string type = cleanAddr.Substring(0, 1).ToUpper();
                    string addrPart = cleanAddr.Substring(1);
                    int index;

                    if (type == "X" || type == "Y")
                    {
                        index = Convert.ToInt32(addrPart, 8);
                    }
                    else
                    {
                        index = int.Parse(addrPart);
                    }

                    switch (type)
                    {
                        case "D":
                            if (suffix.StartsWith("A")) // ASCII String (e.g., D100.A4)
                            {
                                int len = int.Parse(suffix.Substring(1));
                                results[addr] = await ReadAsciiAsync(index, len);
                            }
                            else if (suffix.StartsWith("L")) // Length Array (e.g., D100.L3)
                            {
                                int len = int.Parse(suffix.Substring(1));
                                results[addr] = await ReadWordsAsync(index, len);
                            }
                            else if (suffix == "F") // Float
                                results[addr] = await ReadData32Async(index, true);
                            else if (suffix == "D") // DWORD
                                results[addr] = await ReadData32Async(index, false);
                            else if (suffix == "S") // Signed
                                results[addr] = await ReadWordAsync(index, true);
                            else // Default: USHORT
                                results[addr] = await ReadWordAsync(index, false);
                            break;
                        case "M":
                            results[addr] = await ReadBitAsync(index, 0x90);
                            break;
                        case "X":
                            results[addr] = await ReadBitAsync(index, 0x9C);
                            break;
                        case "Y":
                            results[addr] = await ReadBitAsync(index, 0x9D);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogTrace("Failed to read address {Addr}: {Msg}", addr, ex.Message);
                    await ClearBufferAsync();
                }
            }
            }
            finally
            {
            _syncLock.Release();
            }

            return results;
            }

            private async Task<object> ReadWordAsync(int address, bool signed)
            {
            if (_stream == null) return 0;

            byte[] request = {
            0x50, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x0C, 0x00, 0x10, 0x00,
            0x01, 0x04, 0x00, 0x00,
            (byte)(address & 0xFF), (byte)((address >> 8) & 0xFF), (byte)((address >> 16) & 0xFF),
            0xA8, 0x01, 0x00
            };

            await _stream.WriteAsync(request, 0, request.Length);
            byte[] response = await ReadExactAsync(13);

            if (response.Length < 13 || response[0] != 0xD0 || response[9] != 0 || response[10] != 0) return 0;

            // Diagnostic Logging
            _logger.LogTrace("[MC RAW] D{Addr} Response: {Hex}", address + 1, BitConverter.ToString(response));

            if (signed)
            return BitConverter.ToInt16(response, 11);
            else
            return BitConverter.ToUInt16(response, 11); // Standard USHORT
            }

            private async Task<object> ReadData32Async(int address, bool isFloat)
            {
                if (_stream == null) return 0;

                byte[] request = {
                0x50, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x0C, 0x00, 0x10, 0x00,
                0x01, 0x04, 0x00, 0x00,
                (byte)(address & 0xFF), (byte)((address >> 8) & 0xFF), (byte)((address >> 16) & 0xFF),
                0xA8, 0x02, 0x00 // Count: 2 words
                };

                await _stream.WriteAsync(request, 0, request.Length);
                byte[] response = await ReadExactAsync(15);

                if (response.Length < 15 || response[9] != 0 || response[10] != 0) return 0;

                if (isFloat)
                return BitConverter.ToSingle(response, 11);
                else
                return BitConverter.ToUInt32(response, 11);
            }

            private async Task<string> ReadAsciiAsync(int address, int wordCount)
            {
                var words = await ReadWordsAsync(address, wordCount);
                if (words is ushort[] uwords)
                {
                    byte[] bytes = new byte[uwords.Length * 2];
                    for (int i = 0; i < uwords.Length; i++)
                    {
                        // PLC words are usually little-endian (Low byte first)
                        bytes[i * 2] = (byte)(uwords[i] & 0xFF);
                        bytes[i * 2 + 1] = (byte)((uwords[i] >> 8) & 0xFF);
                    }
                    return System.Text.Encoding.ASCII.GetString(bytes).TrimEnd('\0', ' ');
                }
                return "";
            }

            private async Task<object> ReadWordsAsync(int address, int count)
            {
                if (_stream == null || count <= 0) return Array.Empty<ushort>();

                byte[] request = {
                    0x50, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x0C, 0x00, 0x10, 0x00,
                    0x01, 0x04, 0x00, 0x00,
                    (byte)(address & 0xFF), (byte)((address >> 8) & 0xFF), (byte)((address >> 16) & 0xFF),
                    0xA8, (byte)(count & 0xFF), (byte)((count >> 8) & 0xFF)
                };

                await _stream.WriteAsync(request, 0, request.Length);
                int expectedLen = 11 + (count * 2);
                byte[] response = await ReadExactAsync(expectedLen);

                if (response.Length < expectedLen || response[9] != 0 || response[10] != 0) 
                    return Array.Empty<ushort>();

                ushort[] results = new ushort[count];
                for (int i = 0; i < count; i++)
                {
                    results[i] = BitConverter.ToUInt16(response, 11 + (i * 2));
                }
                return results;
            }


    private async Task<bool> ReadBitAsync(int address, byte deviceCode)
    {
        if (_stream == null) return false;

        byte[] request = {
            0x50, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x0C, 0x00, 0x10, 0x00,
            0x01, 0x04, 0x01, 0x00, // Subcommand 0001
            (byte)(address & 0xFF), (byte)((address >> 8) & 0xFF), (byte)((address >> 16) & 0xFF),
            deviceCode, 0x01, 0x00
        };

        await _stream.WriteAsync(request, 0, request.Length);
        byte[] response = await ReadExactAsync(12);

        if (response.Length < 12) return false;
        // Check Subheader (D0 00) and End Code
        if (response[0] != 0xD0 || response[9] != 0 || response[10] != 0) return false;

        // MC Protocol Bit Read: ON = 0x10, OFF = 0x00 (High 4 bits for the 1st bit)
        return (response[11] & 0x10) == 0x10;
    }

    private async Task<byte[]> ReadExactAsync(int count)
    {
        byte[] buffer = new byte[count];
        int offset = 0;
        using var cts = new CancellationTokenSource(1000); // 1s timeout for reading
        try
        {
            while (offset < count)
            {
                int read = await _stream!.ReadAsync(buffer, offset, count - offset, cts.Token);
                if (read == 0) return Array.Empty<byte>();
                offset += read;
            }
            return buffer;
        }
        catch
        {
            return Array.Empty<byte>();
        }
    }

    private async Task ClearBufferAsync()
    {
        if (_stream != null && _stream.DataAvailable)
        {
            byte[] temp = new byte[1024];
            await _stream.ReadAsync(temp, 0, temp.Length);
        }
    }

    public async Task<bool> WriteAsync(string address, object value, CancellationToken ct)
    {
        await _syncLock.WaitAsync(ct);
        try
        {
            if (_stream == null || _client == null || !_client.Connected)
            {
                _logger.LogWarning("[{MachineId}] [MC WRITE] Not connected, cannot write {Value} to {Addr}", _machineId, value, address);
                return false;
            }

            string cleanAddr = address.Split('.')[0];
            string type = cleanAddr.Substring(0, 1).ToUpper();
            int index = int.Parse(cleanAddr.Substring(1));

            bool success;
            switch (type)
            {
                case "D":
                    success = await WriteWordAsync(index, Convert.ToUInt16(value));
                    break;
                case "M":
                    success = await WriteBitAsync(index, 0x90, Convert.ToBoolean(value));
                    break;
                case "Y":
                    success = await WriteBitAsync(index, 0x9D, Convert.ToBoolean(value));
                    break;
                default:
                    _logger.LogWarning("[{MachineId}] [MC WRITE] Unsupported address type for write: {Addr}", _machineId, address);
                    return false;
            }

            _logger.LogInformation("[{MachineId}] [MC WRITE] {Result} writing {Value} to {Addr}", _machineId, success ? "Success" : "Failed", value, address);
            return success;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[{MachineId}] [MC WRITE] Error writing {Value} to {Addr}", _machineId, value, address);
            return false;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private async Task<bool> WriteWordAsync(int address, ushort value)
    {
        if (_stream == null) return false;

        byte[] request = {
            0x50, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x0E, 0x00, 0x10, 0x00,
            0x01, 0x14, 0x00, 0x00, // Command 1401 (batch write), subcommand 0000 (word)
            (byte)(address & 0xFF), (byte)((address >> 8) & 0xFF), (byte)((address >> 16) & 0xFF),
            0xA8, 0x01, 0x00, // Device code D, count 1
            (byte)(value & 0xFF), (byte)((value >> 8) & 0xFF)
        };

        await _stream.WriteAsync(request, 0, request.Length);
        byte[] response = await ReadExactAsync(11);

        return response.Length >= 11 && response[9] == 0 && response[10] == 0;
    }

    private async Task<bool> WriteBitAsync(int address, byte deviceCode, bool value)
    {
        if (_stream == null) return false;

        byte[] request = {
            0x50, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x0D, 0x00, 0x10, 0x00,
            0x01, 0x14, 0x01, 0x00, // Command 1401 (batch write), subcommand 0001 (bit)
            (byte)(address & 0xFF), (byte)((address >> 8) & 0xFF), (byte)((address >> 16) & 0xFF),
            deviceCode, 0x01, 0x00, // Device code, count 1
            (byte)(value ? 0x10 : 0x00)
        };

        await _stream.WriteAsync(request, 0, request.Length);
        byte[] response = await ReadExactAsync(11);

        return response.Length >= 11 && response[9] == 0 && response[10] == 0;
    }

    public void Dispose()
    {
        _syncLock.Dispose();
        _stream?.Dispose();
        _client?.Dispose();
    }
}

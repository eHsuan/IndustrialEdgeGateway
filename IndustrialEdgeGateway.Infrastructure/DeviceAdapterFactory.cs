using System;
using IndustrialEdgeGateway.Domain.Entities;
using IndustrialEdgeGateway.Domain.Interfaces;
using IndustrialEdgeGateway.Infrastructure.Adapters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IndustrialEdgeGateway.Infrastructure.Factories;

public class DeviceAdapterFactory
{
    private readonly IServiceProvider _serviceProvider;

    public DeviceAdapterFactory(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public IDeviceAdapter CreateAdapter(DeviceDefinition device)
    {
        var protocol = device.Protocol ?? "Mock";
        
        return protocol.ToLower() switch
        {
            "modbus" or "modbus-tcp" => CreateModbusTcpAdapter(device),
            "modbus-rtu" => CreateModbusRtuAdapter(device),
            "omron-fins" => new OmronFinsAdapter(
                device.Host ?? "127.0.0.1",
                device.Port,
                device.PcNode ?? 100,
                _serviceProvider.GetRequiredService<ILogger<OmronFinsAdapter>>(),
                device.MachineId),
            "mcprotocol" => new McProtocolAdapter(
                device.Host ?? "127.0.0.1",
                device.Port,
                _serviceProvider.GetRequiredService<ILogger<McProtocolAdapter>>(),
                device.MachineId),
            _ => new MockDeviceAdapter()
        };
    }

    private IDeviceAdapter CreateModbusTcpAdapter(DeviceDefinition device)
    {
        var host = device.Host ?? "127.0.0.1";
        var port = device.Port;
        var slaveId = device.SlaveId ?? 1;
        return new ModbusTcpAdapter(host, port, slaveId, _serviceProvider.GetRequiredService<ILogger<ModbusTcpAdapter>>(), device.MachineId);
    }

    private IDeviceAdapter CreateModbusRtuAdapter(DeviceDefinition device)
    {
        var portName = device.SerialPort ?? "COM1";
        var baudRate = device.BaudRate ?? 9600;
        var slaveId = device.SlaveId ?? 1;

        return new ModbusRtuAdapter(portName, baudRate, slaveId, _serviceProvider.GetRequiredService<ILogger<ModbusRtuAdapter>>(), device.MachineId);
    }
}

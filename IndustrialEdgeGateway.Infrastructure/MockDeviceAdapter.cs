using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IndustrialEdgeGateway.Domain.Interfaces;

namespace IndustrialEdgeGateway.Infrastructure.Adapters;

public class MockDeviceAdapter : IDeviceAdapter
{
    private int _counter = 0;
    private readonly Random _random = new();
    private List<string> _monitoredAddresses = new();

    public void SetMonitoredAddresses(IEnumerable<string> addresses)
    {
        // 之前這裡是空實作，導致 Mock 一律回傳寫死的 M0/D100/D200/LOT_ID 範例點位，
        // 不管這台裝置實際有沒有設定 Variable，畫面上永遠會多出這 4 個假資料。
        // 改成只模擬「這台裝置實際監看的位址」，沒設定 Variable 時就不會有任何資料。
        _monitoredAddresses = addresses.ToList();
    }

    public Task<Dictionary<string, object>> ReadAllAsync(CancellationToken ct)
    {
        _counter++;

        var data = new Dictionary<string, object>();
        foreach (var addr in _monitoredAddresses)
        {
            string cleanAddr = addr.Split('.')[0].Trim().ToUpper();
            if (cleanAddr.StartsWith("M"))
            {
                // 位元類型位址：每 10 次輪詢模擬觸發一次 (適合測試 RISING/FALLING)
                data[addr] = _counter % 10 == 0 ? 1 : 0;
            }
            else
            {
                data[addr] = _random.Next(0, 100);
            }
        }

        return Task.FromResult(data);
    }

    public Task<bool> WriteAsync(string address, object value, CancellationToken ct)
    {
        Console.WriteLine($"[MOCK WRITE] {address} = {value}");
        return Task.FromResult(true);
    }
}

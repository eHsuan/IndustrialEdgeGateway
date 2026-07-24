# Industrial Edge Gateway (Enterprise Version)

這是一個專為工業環境設計的高效能、高可靠 Edge Gateway，採用 .NET 8 開發。

## 🚀 核心模組

- **多協議適配 (IDeviceAdapter)**:
  - `Mock`: 模擬測試。
  - `ModbusTcp`: 支援 Block Read (區塊讀取優化)。
  - `McProtocol`: 支援三菱 Q/FX 系列 PLC (3E Frame)。
- **規則引擎 (TriggerExpression)**:
  - 支援 AST 解析，具備 `AND`, `OR`, `RISING`, `FALLING`, `CHANGE` 邏輯。
- **數據模型**:
  - 完整實作 SECS/GEM 的 **VID** (變數), **CEID** (事件), **ALID** (警報)。
- **可靠傳輸**:
  - **SQLite Outbox Pattern**: 斷線時數據安全緩衝。
  - **MQTT LWT & Heartbeat**: 異常斷線偵測與定時狀態上報。
- **雙向通訊**:
  - 接收 MQTT `cmd/write` 指令直接寫入 PLC 暫存器。

## 🖥️ 管理介面 (WinForms)

- **Real-time Monitoring**: 監視 PLC 地址數值、MQTT 統計與即時 Log。
- **Alarm Console**: 顯示目前尚未解除的設備警報。
- **System Configuration**: 線上編輯 VID/CEID/ALID，並支援 **JSON 匯入/匯出** 快速部署。

## 🛠️ 快速開始

### 1. 配置設定
修改 `appsettings.json`:
- `Device:Protocol`: 設定為 `Modbus`, `McProtocol` 或 `Mock`。
- `Mqtt:Username/Password`: 填入 Broker 認證資訊。

### 2. 啟動 Gateway (介面版)
```powershell
cd IndustrialEdgeGateway.WinForms
dotnet run
```

### 3. 啟動 Gateway (容器版)
```bash
docker-compose up --build
```

## 📡 MQTT Topic 定義

- **事件**: `factory/{site}/machine/{id}/event`
- **警報**: `factory/{site}/machine/{id}/alarm`
- **狀態/心跳**: `factory/{site}/machine/{id}/status`
- **控制指令**: `factory/{site}/machine/{id}/cmd/write`

## 🛡️ 可靠性設計
- **Exponential Backoff**: 傳輸失敗自動按倍數延遲重試。
- **Thread-safe Metrics**: 採用原子操作確保統計數據準確。
- **Batch Processing**: Modbus 地址鄰近合併，大幅降低 PLC 通訊負載。

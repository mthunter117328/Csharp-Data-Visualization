# Modbus TCP PLC / HMI 模擬器

這是一個 WPF (.NET 8, Windows) 桌面工具，模擬工業現場常見的 **PLC** 與 **HMI** 之間透過 **Modbus TCP** 通訊的情境。協定部分使用 [NModbus](https://github.com/NModbus/NModbus) 函式庫實作，與真實 PLC（三菱、台達、Siemens 等支援 Modbus TCP 的機種）相容。

## 功能

* 視窗內有 **PLC 模擬器** 與 **HMI 模擬器** 兩個分頁，各自獨立運作。
* 每個分頁都可以即時切換 **主站 Master (Client)** 或 **從站 Slave (Server)** 模式，並自訂 IP、Port、站號 (Unit ID)。
  * PLC 分頁預設為從站（監聽 `0.0.0.0:502`），符合一般 PLC 作為 Modbus Server 的習慣。
  * HMI 分頁預設為主站（連線到 `127.0.0.1:502`），符合一般 HMI 作為 Modbus Client、主動輪詢 PLC 的習慣。
  * 兩個分頁的角色都可以反過來切換，所以也可以用 PLC 分頁去測試別人的 HMI（PLC 分頁切成 Master），或是用 HMI 分頁去模擬一台 Slave 給別人的主站連線測試。
* **計數器**：對應 Holding Register（位址 0 / 40001）。從站每次偵測到按鈕 Coil 被寫入 ON（不管是來自網路上的主站，還是本機按鈕），就會將計數器 +1，並提供「重置計數器」按鈕歸零。
* **按鈕**：對應 Coil（位址 0 / 00001）。按下後會寫入 ON，模擬瞬時按鈕觸點，從站端會在短暫延遲後自動將 Coil 復歸 OFF。
* 每個分頁都有獨立的通訊紀錄區，方便觀察連線、輪詢與按鈕事件。

## 資料對應表

| 功能 | Modbus 資料型態 | 位址 | Function Code |
|---|---|---|---|
| 計數器 | Holding Register | 0 (40001) | 0x03 讀取 / 0x06 寫入 |
| 按鈕 | Coil | 0 (00001) | 0x01 讀取 / 0x05 寫入 |

## 使用方式

1. 在 **PLC 模擬器** 分頁按「啟動」（預設從站模式，監聽 502 埠）。
2. 在 **HMI 模擬器** 分頁按「啟動」（預設主站模式，連線到 `127.0.0.1:502`）。
3. 在 HMI 分頁按下「按下按鈕」，會透過 TCP 寫入 PLC 分頁的 Coil；PLC 分頁的計數器隨即 +1，HMI 分頁下一次輪詢就會顯示更新後的數值。
4. 若要對接真實設備，把對應分頁的 IP/Port/站號改成實際 PLC 或 HMI 的設定即可；要讓本工具反過來扮演對方的角色，只要切換該分頁的「主站/從站」單選鈕。

## 專案結構

```
src/
  ModbusSim.Core/   與 UI 無關的 Modbus TCP 邏輯 (ModbusDeviceService)，可同時扮演 Master 或 Slave
  ModbusSim.Wpf/     WPF UI，DeviceControl 是共用的單一裝置畫面，MainWindow 用分頁各放一份
ModbusTcpSimulator.sln
```

## 建置與執行

需要安裝 [.NET 8 SDK](https://dotnet.microsoft.com/download) 並在 **Windows** 上執行（WPF 僅支援 Windows）：

```
cd projects/modbus-tcp-simulator
dotnet build
dotnet run --project src/ModbusSim.Wpf
```

> 註：此程式碼是在沒有 Windows / .NET SDK 的環境中撰寫的，尚未實際編譯執行過，請在本機建置後再驗證行為；若遇到編譯錯誤歡迎回報。

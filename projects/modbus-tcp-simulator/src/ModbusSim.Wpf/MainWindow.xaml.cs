using System.Windows;
using ModbusSim.Core;

namespace ModbusSim.Wpf;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // Defaults match a typical setup: the PLC is the Modbus TCP server (Slave) the
        // real network listens on, and the HMI is the Modbus TCP client (Master) that
        // polls it. Both tabs can have their Master/Slave role flipped at any time,
        // e.g. to test this app's PLC tab against a real third-party HMI acting as Master,
        // or this app's HMI tab against a real PLC.
        PlcControl.Configure("PLC 模擬器 (預設：從站 Slave / Server)", DeviceRole.Slave, "0.0.0.0", 502, 1);
        HmiControl.Configure("HMI 模擬器 (預設：主站 Master / Client)", DeviceRole.Master, "127.0.0.1", 502, 1);
    }
}

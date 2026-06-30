using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ModbusSim.Core;

namespace ModbusSim.Wpf;

/// <summary>
/// One simulated Modbus TCP device (used for both the "PLC" and "HMI" tabs).
/// Role, address, port and unit ID are all editable, so either tab can be
/// switched between Master (Client) and Slave (Server) at any time.
/// </summary>
public partial class DeviceControl : UserControl
{
    private readonly ModbusDeviceService _service = new();

    public DeviceControl()
    {
        InitializeComponent();

        _service.LogMessage += (_, message) => Dispatcher.Invoke(() => AppendLog(message));
        _service.ConnectionStateChanged += (_, connected) => Dispatcher.Invoke(() => OnConnectionStateChanged(connected));
        _service.CounterChanged += (_, value) => Dispatcher.Invoke(() => CounterText.Text = value.ToString());
        _service.ButtonStateChanged += (_, pressed) => Dispatcher.Invoke(() => OnButtonStateChanged(pressed));
    }

    public void Configure(string title, DeviceRole defaultRole, string defaultAddress, int defaultPort, byte defaultUnitId)
    {
        TitleText.Text = title;
        AddressBox.Text = defaultAddress;
        PortBox.Text = defaultPort.ToString();
        UnitIdBox.Text = defaultUnitId.ToString();

        if (defaultRole == DeviceRole.Master)
        {
            MasterRadio.IsChecked = true;
        }
        else
        {
            SlaveRadio.IsChecked = true;
        }

        UpdateAddressLabel();
    }

    private void Role_Changed(object sender, RoutedEventArgs e) => UpdateAddressLabel();

    private void UpdateAddressLabel()
    {
        if (AddressLabel == null)
        {
            return;
        }

        AddressLabel.Text = MasterRadio.IsChecked == true
            ? "目標 IP (要連線的裝置):"
            : "監聽 IP (通常用 0.0.0.0):";
    }

    private async void StartStopButton_Click(object sender, RoutedEventArgs e)
    {
        if (_service.IsRunning)
        {
            _service.Stop();
            return;
        }

        if (!ushort.TryParse(PortBox.Text, out ushort port))
        {
            MessageBox.Show("連接埠必須是 0-65535 的數字。", "輸入錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!byte.TryParse(UnitIdBox.Text, out byte unitId))
        {
            MessageBox.Show("站號 (Unit ID) 必須是 0-255 的數字。", "輸入錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DeviceRole role = MasterRadio.IsChecked == true ? DeviceRole.Master : DeviceRole.Slave;

        StartStopButton.IsEnabled = false;
        try
        {
            await _service.StartAsync(role, AddressBox.Text.Trim(), port, unitId);
            SetControlsEnabled(running: true);
            StartStopButton.Content = "停止";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"啟動失敗: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            StartStopButton.IsEnabled = true;
        }
    }

    private void SetControlsEnabled(bool running)
    {
        MasterRadio.IsEnabled = !running;
        SlaveRadio.IsEnabled = !running;
        AddressBox.IsEnabled = !running;
        PortBox.IsEnabled = !running;
        UnitIdBox.IsEnabled = !running;
        PushButton.IsEnabled = running;
        ResetButton.IsEnabled = running;
    }

    private void OnConnectionStateChanged(bool connected)
    {
        StatusDot.Fill = connected ? Brushes.LimeGreen : Brushes.Gray;
        StatusText.Text = connected
            ? (_service.Role == DeviceRole.Slave ? "監聽中" : "已連線")
            : "未啟動";

        if (!connected)
        {
            // Covers both the user clicking Stop and the background loop ending on its own
            // (lost connection, remote closed the socket, listener error, etc).
            SetControlsEnabled(running: false);
            StartStopButton.Content = "啟動";
            StartStopButton.IsEnabled = true;
        }
    }

    private void OnButtonStateChanged(bool pressed)
    {
        ButtonStateText.Text = pressed ? "ON" : "OFF";
        PushButton.Background = pressed ? Brushes.OrangeRed : SystemColors.ControlBrush;
    }

    private async void PushButton_Click(object sender, RoutedEventArgs e) => await _service.PressButtonAsync();

    private async void ResetButton_Click(object sender, RoutedEventArgs e) => await _service.ResetCounterAsync();

    private void AppendLog(string message)
    {
        LogList.Items.Add($"[{DateTime.Now:HH:mm:ss}] {message}");
        while (LogList.Items.Count > 300)
        {
            LogList.Items.RemoveAt(0);
        }

        LogList.ScrollIntoView(LogList.Items[^1]);
    }
}

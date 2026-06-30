using System.Net;
using System.Net.Sockets;
using NModbus;
using NModbus.Data;
using NModbus.Device;

namespace ModbusSim.Core;

/// <summary>
/// Drives one simulated Modbus TCP device (a "PLC" or an "HMI") that can be switched
/// between Master (client) and Slave (server) at connect time.
///
/// Data map (same for every instance, so a Master instance always lines up with a Slave instance):
///   - Counter -> Holding Register at <see cref="CounterAddress"/> (function codes 0x03/0x06).
///   - Button  -> Coil at <see cref="ButtonCoilAddress"/> (function codes 0x01/0x05).
///
/// Pressing the button always means "write the coil ON"; whichever side is acting as the
/// Slave is the one that owns the counter, and increments it whenever it observes the coil
/// go ON (whether that write came from this app's own Master tab or a real external device),
/// then resets the coil back to OFF a moment later to emulate a momentary pushbutton contact.
/// </summary>
public sealed class ModbusDeviceService : IDisposable
{
    public const ushort CounterAddress = 0;
    public const ushort ButtonCoilAddress = 0;

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan ButtonPulseDuration = TimeSpan.FromMilliseconds(250);

    private readonly SemaphoreSlim _masterLock = new(1, 1);

    private CancellationTokenSource? _cts;
    private Task? _backgroundTask;
    private IModbusMaster? _master;
    private IModbusTcpSlaveNetwork? _slaveNetwork;
    private SlaveDataStore? _dataStore;
    private byte _unitId;

    public DeviceRole Role { get; private set; }
    public bool IsRunning { get; private set; }
    public ushort CounterValue { get; private set; }
    public bool ButtonState { get; private set; }

    public event EventHandler<string>? LogMessage;
    public event EventHandler<bool>? ConnectionStateChanged;
    public event EventHandler<ushort>? CounterChanged;
    public event EventHandler<bool>? ButtonStateChanged;

    /// <summary>
    /// Starts the device. For <see cref="DeviceRole.Slave"/>, <paramref name="address"/> is the
    /// local address to listen on (use "0.0.0.0" / "Any" for all interfaces). For
    /// <see cref="DeviceRole.Master"/>, it is the remote host to connect to.
    /// </summary>
    public async Task StartAsync(DeviceRole role, string address, int port, byte unitId)
    {
        if (IsRunning)
        {
            throw new InvalidOperationException("Already running. Call Stop() first.");
        }

        Role = role;
        _unitId = unitId;
        _cts = new CancellationTokenSource();
        var factory = new ModbusFactory();

        try
        {
            if (role == DeviceRole.Slave)
            {
                await StartSlaveAsync(factory, address, port, unitId, _cts.Token);
            }
            else
            {
                await StartMasterAsync(factory, address, port, unitId, _cts.Token);
            }
        }
        catch
        {
            _cts.Dispose();
            _cts = null;
            throw;
        }
    }

    public void Stop()
    {
        if (_cts == null)
        {
            return;
        }

        _cts.Cancel();
        _master?.Dispose();
        _master = null;
        _slaveNetwork?.Dispose();
        _slaveNetwork = null;
        _dataStore = null;
        _cts.Dispose();
        _cts = null;

        IsRunning = false;
        RaiseConnectionStateChanged(false);
    }

    /// <summary>
    /// Simulates pressing the physical button: as a Master this writes the remote coil,
    /// as a Slave this is the same as someone pressing the button on the unit itself.
    /// </summary>
    public async Task PressButtonAsync()
    {
        if (!IsRunning)
        {
            return;
        }

        if (Role == DeviceRole.Master)
        {
            await _masterLock.WaitAsync();
            try
            {
                await _master!.WriteSingleCoilAsync(_unitId, ButtonCoilAddress, true);
                RaiseLog("已送出按鈕訊號 (寫入 Coil = ON)");
            }
            catch (Exception ex)
            {
                RaiseLog($"按鈕寫入失敗: {ex.Message}");
            }
            finally
            {
                _masterLock.Release();
            }
        }
        else
        {
            RaiseLog("本機按鈕被按下");
            HandleButtonPressed();
        }
    }

    /// <summary>Resets the counter back to zero (locally if Slave, over the network if Master).</summary>
    public async Task ResetCounterAsync()
    {
        if (!IsRunning)
        {
            return;
        }

        if (Role == DeviceRole.Master)
        {
            await _masterLock.WaitAsync();
            try
            {
                await _master!.WriteSingleRegisterAsync(_unitId, CounterAddress, 0);
                RaiseLog("已送出計數器歸零指令");
            }
            catch (Exception ex)
            {
                RaiseLog($"計數器歸零失敗: {ex.Message}");
            }
            finally
            {
                _masterLock.Release();
            }
        }
        else if (_dataStore != null)
        {
            _dataStore.HoldingRegisters.WritePoints(CounterAddress, new ushort[] { 0 });
            RaiseLog("計數器已歸零");
            RaiseCounterChanged(0);
        }
    }

    private async Task StartSlaveAsync(ModbusFactory factory, string address, int port, byte unitId, CancellationToken ct)
    {
        IPAddress bindAddress = string.IsNullOrWhiteSpace(address) || address.Trim() is "0.0.0.0" or "Any"
            ? IPAddress.Any
            : IPAddress.Parse(address);

        var listener = new TcpListener(bindAddress, port);
        try
        {
            listener.Start();
        }
        catch (Exception ex)
        {
            RaiseLog($"啟動監聽失敗: {ex.Message}");
            throw;
        }

        _dataStore = new SlaveDataStore();
        _dataStore.CoilDiscretes.AfterWrite += CoilDiscretes_AfterWrite;

        IModbusTcpSlaveNetwork network = factory.CreateSlaveNetwork(listener);
        network.AddSlave(factory.CreateSlave(unitId, _dataStore));
        _slaveNetwork = network;

        IsRunning = true;
        CounterValue = 0;
        ButtonState = false;
        RaiseConnectionStateChanged(true);
        RaiseCounterChanged(0);
        RaiseButtonStateChanged(false);
        RaiseLog($"以從站 (Slave/Server) 模式啟動，監聽埠 {port}，站號 {unitId}");

        _backgroundTask = Task.Run(async () =>
        {
            try
            {
                await network.ListenAsync(ct);
            }
            catch (OperationCanceledException)
            {
                // expected on Stop()
            }
            catch (Exception ex)
            {
                RaiseLog($"監聽中斷: {ex.Message}");
            }
            finally
            {
                listener.Stop();
                IsRunning = false;
                RaiseConnectionStateChanged(false);
            }
        }, CancellationToken.None);
    }

    private async Task StartMasterAsync(ModbusFactory factory, string address, int port, byte unitId, CancellationToken ct)
    {
        var client = new TcpClient();
        try
        {
            RaiseLog($"嘗試以主站 (Master/Client) 模式連線到 {address}:{port} ...");
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(TimeSpan.FromSeconds(5));
            await client.ConnectAsync(address, port, connectCts.Token);
        }
        catch (Exception ex)
        {
            RaiseLog($"連線失敗: {ex.Message}");
            client.Dispose();
            throw;
        }

        IModbusMaster master = factory.CreateMaster(client);
        master.Transport.ReadTimeout = 1000;
        master.Transport.Retries = 1;
        _master = master;

        IsRunning = true;
        RaiseConnectionStateChanged(true);
        RaiseLog($"已連線到 {address}:{port}，站號 {unitId}");

        _backgroundTask = Task.Run(() => RunMasterPollLoopAsync(unitId, ct), CancellationToken.None);
    }

    private async Task RunMasterPollLoopAsync(byte unitId, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await _masterLock.WaitAsync(ct);
                try
                {
                    ushort[] counter = await _master!.ReadHoldingRegistersAsync(unitId, CounterAddress, 1);
                    RaiseCounterChanged(counter[0]);

                    bool[] coil = await _master.ReadCoilsAsync(unitId, ButtonCoilAddress, 1);
                    RaiseButtonStateChanged(coil[0]);
                }
                finally
                {
                    _masterLock.Release();
                }

                await Task.Delay(PollInterval, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // expected on Stop()
        }
        catch (Exception ex)
        {
            RaiseLog($"輪詢中斷: {ex.Message}");
        }
        finally
        {
            IsRunning = false;
            RaiseConnectionStateChanged(false);
        }
    }

    private void CoilDiscretes_AfterWrite(object? sender, PointEventArgs e)
    {
        if (_dataStore == null)
        {
            return;
        }

        if (ButtonCoilAddress < e.StartAddress || ButtonCoilAddress >= e.StartAddress + e.NumberOfPoints)
        {
            return;
        }

        bool pressed = _dataStore.CoilDiscretes.ReadPoints(ButtonCoilAddress, 1)[0];
        if (pressed)
        {
            RaiseLog("收到遠端按鈕訊號 (Coil 被寫入 ON)");
            HandleButtonPressed();
        }
    }

    private void HandleButtonPressed()
    {
        if (_dataStore == null)
        {
            return;
        }

        ushort current = _dataStore.HoldingRegisters.ReadPoints(CounterAddress, 1)[0];
        ushort next = (ushort)(current + 1);
        _dataStore.HoldingRegisters.WritePoints(CounterAddress, new[] { next });
        RaiseCounterChanged(next);

        _dataStore.CoilDiscretes.WritePoints(ButtonCoilAddress, new[] { true });
        RaiseButtonStateChanged(true);

        _ = ResetCoilAfterDelayAsync();
    }

    private async Task ResetCoilAfterDelayAsync()
    {
        CancellationToken ct = _cts?.Token ?? CancellationToken.None;
        try
        {
            await Task.Delay(ButtonPulseDuration, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (_dataStore == null)
        {
            return;
        }

        _dataStore.CoilDiscretes.WritePoints(ButtonCoilAddress, new[] { false });
        RaiseButtonStateChanged(false);
    }

    private void RaiseLog(string message) => LogMessage?.Invoke(this, message);

    private void RaiseConnectionStateChanged(bool connected) => ConnectionStateChanged?.Invoke(this, connected);

    private void RaiseCounterChanged(ushort value)
    {
        CounterValue = value;
        CounterChanged?.Invoke(this, value);
    }

    private void RaiseButtonStateChanged(bool pressed)
    {
        ButtonState = pressed;
        ButtonStateChanged?.Invoke(this, pressed);
    }

    public void Dispose() => Stop();
}

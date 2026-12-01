using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace PodBridge;

/// <summary>Listens for Apple proximity-pairing advertisements over Bluetooth LE.</summary>
internal sealed class AirPodsScanner : IDisposable
{
    const ushort AppleCompanyId = 0x004C;
    readonly BluetoothLEAdvertisementWatcher _watcher;

    /// <summary>Raised on a background thread.</summary>
    public event Action<Sighting>? Seen;
    public event Action<string>? StatusChanged;

    /// <param name="active">Passive (default) only listens. Active also sends scan requests to every
    /// nearby device; only useful if an adapter reports too few broadcasts in passive mode.</param>
    public AirPodsScanner(bool active = false)
    {
        _watcher = new BluetoothLEAdvertisementWatcher
        {
            ScanningMode = active ? BluetoothLEScanningMode.Active : BluetoothLEScanningMode.Passive,
        };
        _watcher.Received += OnReceived;
        _watcher.Stopped += (_, e) =>
        {
            // Our own pauses aren't news; errors (e.g. Bluetooth turned off) are.
            if (e.Error != Windows.Devices.Bluetooth.BluetoothError.Success || _wantRunning)
            {
                _announced = false;
                StatusChanged?.Invoke($"Bluetooth scanner stopped ({e.Error}).");
            }
        };
    }

    volatile bool _wantRunning;
    bool _announced, _failLogged;

    public BluetoothLEAdvertisementWatcherStatus Status => _watcher.Status;

    /// <summary>True unless the scanner was paused on purpose (to leave the radio free for audio).</summary>
    public bool WantsRunning => _wantRunning;

    public bool Running => _watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started;

    public void Start()
    {
        _wantRunning = true;
        try
        {
            if (_watcher.Status != BluetoothLEAdvertisementWatcherStatus.Started)
            {
                _watcher.Start();
                if (!_announced) StatusChanged?.Invoke("Bluetooth scanner started.");
                _announced = true;
                _failLogged = false;
            }
        }
        catch (Exception ex)
        {
            _announced = false;
            if (!_failLogged) StatusChanged?.Invoke("Couldn't start the Bluetooth scanner (is Bluetooth on?): " + ex.Message);
            _failLogged = true;
        }
    }

    /// <summary>Stop listening for a while (resume with Start).</summary>
    public void Pause()
    {
        _wantRunning = false;
        try
        {
            if (_watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started) _watcher.Stop();
        }
        catch { }
    }

    void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        try
        {
            foreach (var md in args.Advertisement.ManufacturerData)
            {
                if (md.CompanyId != AppleCompanyId || md.Data == null || md.Data.Length < 9) continue;
                var bytes = new byte[md.Data.Length];
                using (var reader = DataReader.FromBuffer(md.Data)) reader.ReadBytes(bytes);
                if (!ProximityMessage.TryParse(bytes, out var msg)) continue;
                Seen?.Invoke(new Sighting
                {
                    Address = args.BluetoothAddress,
                    Rssi = args.RawSignalStrengthInDBm,
                    Time = DateTime.Now,
                    Msg = msg,
                });
            }
        }
        catch
        {
            // A malformed advertisement must never take the app down.
        }
    }

    public void Dispose()
    {
        try { _watcher.Stop(); } catch { }
    }
}

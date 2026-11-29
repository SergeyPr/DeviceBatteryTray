using DeviceBatteryTray.Services;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace DeviceBatteryTray.Battery;

/// <summary>
/// Listens to the BLE advertisements AirPods broadcast on their own. The watcher runs in passive mode, so the
/// computer only receives: nothing is sent to the earbuds or to anything else, and they are never woken up.
/// Other people's earbuds nearby are heard too; <see cref="AppleBudsMatcher"/> keeps only the user's own,
/// and neither addresses nor raw payloads are ever logged.
/// </summary>
internal static class AppleBleSource
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    /// <summary>Listens for <see cref="Window"/> and returns the best reading for each wanted model.</summary>
    public static IReadOnlyDictionary<ushort, AppleBudsReading> Scan(IReadOnlyCollection<ushort> models)
    {
        var heard = new List<HeardAdvertisement>();
        var gate = new object();
        bool listening = true;

        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
        watcher.Received += (_, e) =>
        {
            foreach (BluetoothLEManufacturerData m in e.Advertisement.ManufacturerData)
            {
                if (m.CompanyId != AppleProximity.AppleCompanyId || m.Data.Length is < 1 or > 64)
                {
                    continue;
                }

                byte[] data = new byte[m.Data.Length];
                using (DataReader reader = DataReader.FromBuffer(m.Data))
                {
                    reader.ReadBytes(data);
                }

                if (AppleProximity.Parse(data) is AppleBudsReading reading && models.Contains(reading.Model))
                {
                    lock (gate)
                    {
                        if (listening)
                        {
                            heard.Add(new HeardAdvertisement(e.BluetoothAddress, e.RawSignalStrengthInDBm, DateTimeOffset.Now, reading));
                        }
                    }
                }
            }
        };

        try
        {
            watcher.Start();
            Thread.Sleep(Window);
            if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Aborted)
            {
                Log.Write("Bluetooth LE scan aborted (is Bluetooth switched off?)");
            }
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            Log.Write("Bluetooth LE scan unavailable: " + e.Message);
        }
        finally
        {
            lock (gate)
            {
                listening = false;
            }

            if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started)
            {
                watcher.Stop();
            }
        }

        var result = new Dictionary<ushort, AppleBudsReading>();
        lock (gate)
        {
            foreach (ushort model in models)
            {
                if (AppleBudsMatcher.Pick(heard, model) is AppleBudsReading picked)
                {
                    result[model] = picked;
                }
            }
        }

        return result;
    }
}

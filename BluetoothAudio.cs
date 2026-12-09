using System.Runtime.InteropServices;

namespace PodBridge;

/// <summary>
/// Connects/disconnects an already-paired Bluetooth audio device the same way the Windows
/// Sound settings "Connect" button does: by sending KSPROPERTY_ONESHOT_RECONNECT /
/// KSPROPERTY_ONESHOT_DISCONNECT to the device's kernel-streaming filter (same technique as the
/// open-source ToothTray). Also reports whether the AirPods' audio endpoint is currently active.
/// </summary>
internal static class BluetoothAudio
{
    public const int ERender = 0, ECapture = 1;
    public const uint StateActive = 0x1, StateDisabled = 0x2, StateNotPresent = 0x4, StateUnplugged = 0x8;
    const uint DEVICE_STATEMASK_ALL = 0xF;
    const uint CLSCTX_ALL = 0x17;
    const uint STGM_READ = 0;
    const ushort VT_LPWSTR = 31;
    const uint KSPROPERTY_TYPE_GET = 0x1;
    const uint KSPROPERTY_ONESHOT_RECONNECT = 0;
    const uint KSPROPERTY_ONESHOT_DISCONNECT = 1;
    static readonly Guid KSPROPSETID_BtAudio = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
    static readonly PROPERTYKEY PKEY_Device_FriendlyName = new() { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };
    // Device instance path of the hardware behind an endpoint, e.g.
    // "{1}.BTHENUM\{0000110B-...}_VID&0001004C_PID&2027\..." for AirPods Pro 3 (Apple = 004C).
    static readonly PROPERTYKEY PKEY_Endpoint_DevicePath = new() { fmtid = new Guid("B3F8FA53-0004-438E-9003-51A46E139BFC"), pid = 2 };

    /// <summary>
    /// One Windows sound endpoint. DeviceName is the Bluetooth device's name, e.g. "Sam's AirPods Pro".
    /// AppleModel is the AirPods model ID in advertisement byte order (e.g. "2720"), when Windows
    /// reports the device as Apple-made; it works whatever the pair is named.
    /// </summary>
    public sealed record EndpointInfo(string Name, string DeviceName, uint State, int Flow, string? AppleModel, string Id = "")
    {
        public bool Active => State == StateActive;
        /// <summary>The call-quality (hands-free) endpoint rather than the stereo one.</summary>
        public bool HandsFree => Name.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Render + capture endpoints of Apple Bluetooth audio devices (found by vendor ID, whatever their name),
    /// plus any whose name contains <paramref name="nameFallback"/> (e.g. "AirPods").
    /// </summary>
    public static List<EndpointInfo> List(string? nameFallback)
    {
        var en = CreateEnumerator();
        var all = new List<(IMMDevice dev, string name, string deviceName, int flow, string? model)>();
        static string IdOf(IMMDevice d) => d.GetId(out string id) == 0 ? id : "";
        foreach (int flow in new[] { ERender, ECapture })
            foreach (var (dev, name, deviceName) in Enumerate(en, flow))
                all.Add((dev, name, deviceName, flow, AppleModelOf(GetString(dev, PKEY_Endpoint_DevicePath))));

        // The stereo endpoint carries the vendor ID; the hands-free ones share its device name.
        var models = all.Where(x => x.model != null)
            .GroupBy(x => x.deviceName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().model, StringComparer.OrdinalIgnoreCase);

        var list = new List<EndpointInfo>();
        foreach (var x in all)
        {
            string? model = models.GetValueOrDefault(x.deviceName);
            bool byName = !string.IsNullOrWhiteSpace(nameFallback)
                && x.name.IndexOf(nameFallback, StringComparison.OrdinalIgnoreCase) >= 0;
            if (model == null && !byName) continue;
            x.dev.GetState(out uint st);
            list.Add(new EndpointInfo(x.name, x.deviceName, st, x.flow, model, IdOf(x.dev)));
        }
        return list;
    }

    /// <summary>"…{0000110B-…}_VID&amp;0001004C_PID&amp;2027\…" (Apple stereo headphones) → "2720".</summary>
    internal static string? AppleModelOf(string? path)
    {
        if (path == null || path.IndexOf("{0000110B", StringComparison.OrdinalIgnoreCase) < 0) return null;
        const string tag = "_VID&0001004C_PID&";
        int i = path.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
        if (i < 0 || i + tag.Length + 4 > path.Length) return null;
        string pid = path.Substring(i + tag.Length, 4).ToUpperInvariant();
        if (!ushort.TryParse(pid, System.Globalization.NumberStyles.HexNumber, null, out _)) return null;
        return pid[2..] + pid[..2];   // the advertisement carries the model ID byte-swapped
    }

    public static bool SameName(string? a, string? b) =>
        a != null && b != null && string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>"Headphones (Sam's AirPods Pro)" → "Sam's AirPods Pro".</summary>
    static string DeviceNameOf(string friendly)
    {
        int a = friendly.IndexOf('('), b = friendly.LastIndexOf(')');
        string n = a >= 0 && b > a ? friendly.Substring(a + 1, b - a - 1) : friendly;
        return Normalize(n);
    }

    public static string Normalize(string n)
    {
        n = n.Replace('\u2019', '\'').Trim();
        foreach (var suffix in new[] { " Hands-Free AG Audio", " Hands-Free AG", " Hands-Free", " Stereo" })
        {
            if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                n = n[..^suffix.Length].Trim();
                break;
            }
        }
        return n;
    }

    /// <param name="deviceName">Bluetooth device name as in <see cref="EndpointInfo.DeviceName"/>.</param>
    public static (bool ok, string detail) Send(string deviceName, bool connect)
    {
        uint prop = connect ? KSPROPERTY_ONESHOT_RECONNECT : KSPROPERTY_ONESHOT_DISCONNECT;
        string verb = connect ? "Connect" : "Disconnect";
        var en = CreateEnumerator();
        var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        var sentVia = new List<string>();

        // Send to every Bluetooth filter behind this device's endpoints (stereo + hands-free),
        // otherwise a disconnect can leave the hands-free profile connected.
        foreach (int flow in new[] { ERender, ECapture })
        {
            foreach (var (dev, name, dn) in Enumerate(en, flow))
            {
                if (!SameName(dn, deviceName)) continue;
                string? filterId = GetFilterId(dev, out string err);
                if (filterId == null) { errors.Add($"{name}: {err}"); continue; }
                if (!tried.Add(filterId)) continue;
                int hr = SendKsProperty(en, filterId, prop);
                if (hr >= 0) sentVia.Add(name);
                else errors.Add($"{name}: 0x{hr:X8}");
            }
        }

        if (sentVia.Count > 0)
            return (true, $"{verb} request sent via {string.Join(", ", sentVia.Distinct())}.");
        if (tried.Count == 0 && errors.Count == 0)
            return (false, $"No sound device for \"{deviceName}\". Is this pair still paired with the PC?");
        return (false, $"{verb} failed: {string.Join("; ", errors)}");
    }

    static IEnumerable<(IMMDevice dev, string name, string deviceName)> Enumerate(IMMDeviceEnumerator en, int flow)
    {
        if (en.EnumAudioEndpoints(flow, DEVICE_STATEMASK_ALL, out var coll) != 0 || coll == null) yield break;
        if (coll.GetCount(out uint n) != 0) yield break;
        for (uint i = 0; i < n; i++)
        {
            if (coll.Item(i, out var dev) != 0 || dev == null) continue;
            string? name = GetFriendlyName(dev);
            if (name == null) continue;
            yield return (dev, name, DeviceNameOf(name));
        }
    }

    static string? GetFilterId(IMMDevice endpoint, out string error)
    {
        error = "";
        Guid iid = typeof(IDeviceTopology).GUID;
        int hr = endpoint.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj);
        if (hr < 0 || obj is not IDeviceTopology topo) { error = $"no topology (0x{hr:X8})"; return null; }
        hr = topo.GetConnector(0, out var connector);
        if (hr < 0 || connector == null) { error = $"no connector (0x{hr:X8})"; return null; }
        hr = connector.GetDeviceIdConnectedTo(out string id);
        if (hr < 0 || string.IsNullOrEmpty(id)) { error = $"no filter (0x{hr:X8})"; return null; }
        return id;
    }

    static int SendKsProperty(IMMDeviceEnumerator en, string filterId, uint propId)
    {
        int hr = en.GetDevice(filterId, out var filter);
        if (hr < 0 || filter == null) return hr < 0 ? hr : unchecked((int)0x80004005);
        Guid iid = typeof(IKsControl).GUID;
        hr = filter.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj);
        if (hr < 0 || obj is not IKsControl ks) return hr < 0 ? hr : unchecked((int)0x80004002);
        var prop = new KSPROPERTY { Set = KSPROPSETID_BtAudio, Id = propId, Flags = KSPROPERTY_TYPE_GET };
        return ks.KsProperty(ref prop, (uint)Marshal.SizeOf<KSPROPERTY>(), IntPtr.Zero, 0, out _);
    }

    static string? GetFriendlyName(IMMDevice dev) => GetString(dev, PKEY_Device_FriendlyName);

    static string? GetString(IMMDevice dev, PROPERTYKEY key)
    {
        if (dev.OpenPropertyStore(STGM_READ, out var store) != 0 || store == null) return null;
        if (store.GetValue(ref key, out PROPVARIANT pv) != 0) return null;
        try { return pv.vt == VT_LPWSTR ? Marshal.PtrToStringUni(pv.p) : null; }
        finally { PropVariantClear(ref pv); }
    }

    // The one place this class is created: a second [ComImport] class with the same CLSID elsewhere
    // makes whichever is used second fail with InvalidCastException. AppAudio uses this too.
    internal static IMMDeviceEnumerator CreateEnumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

    // ---- Default output device ---------------------------------------------------------------

    const int RoleConsole = 0, RoleMultimedia = 1, RoleCommunications = 2;

    /// <summary>ID of Windows' current default playback device, or null.</summary>
    public static string? DefaultOutputId()
    {
        var en = CreateEnumerator();
        if (en.GetDefaultAudioEndpoint(ERender, RoleMultimedia, out var dev) != 0 || dev == null) return null;
        return dev.GetId(out string id) == 0 ? id : null;
    }

    /// <summary>Whether a playback device with this ID is present and active.</summary>
    public static bool IsActiveOutput(string id)
    {
        var en = CreateEnumerator();
        if (en.GetDevice(id, out var dev) != 0 || dev == null) return false;
        return dev.GetState(out uint st) == 0 && st == StateActive;
    }

    /// <summary>
    /// Makes a playback device the Windows default for every role, as the Sound settings page does.
    /// Windows has no public API for this; IPolicyConfig is the long-standing private one sound
    /// switchers use. Returns an error message, or null.
    /// </summary>
    public static string? SetDefaultOutput(string id)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigComObject();
            foreach (int role in new[] { RoleConsole, RoleMultimedia, RoleCommunications })
            {
                int hr = policy.SetDefaultEndpoint(id, role);
                if (hr < 0) return $"0x{hr:X8}";
            }
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    class PolicyConfigComObject { }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int defaultFormat, IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int defaultPeriod, IntPtr period, IntPtr minPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
    }

    // ---- COM interop ----------------------------------------------------------------------

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PROPVARIANT pvar);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPERTYKEY { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPVARIANT
    {
        public ushort vt;
        public ushort r1, r2, r3;
        public IntPtr p;
        public IntPtr p2;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KSPROPERTY { public Guid Set; public uint Id; public uint Flags; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceTopology
    {
        [PreserveSig] int GetConnectorCount(out uint count);
        [PreserveSig] int GetConnector(uint index, out IConnector connector);
        [PreserveSig] int GetSubunitCount(out uint count);
        [PreserveSig] int GetSubunit(uint index, out IntPtr subunit);
        [PreserveSig] int GetPartById(uint id, out IntPtr part);
        [PreserveSig] int GetDeviceId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSignalPath(IntPtr from, IntPtr to, [MarshalAs(UnmanagedType.Bool)] bool rejectMixedPaths, out IntPtr parts);
    }

    [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IConnector
    {
        [PreserveSig] int GetConnectorType(out int type);
        [PreserveSig] int GetDataFlow(out int flow);
        [PreserveSig] int ConnectTo(IntPtr connectTo);
        [PreserveSig] int Disconnect();
        [PreserveSig] int IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);
        [PreserveSig] int GetConnectedTo(out IntPtr connectedTo);
        [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IKsControl
    {
        [PreserveSig] int KsProperty(ref KSPROPERTY property, uint propertyLength, IntPtr propertyData, uint dataLength, out uint bytesReturned);
        [PreserveSig] int KsMethod(IntPtr method, uint methodLength, IntPtr methodData, uint dataLength, out uint bytesReturned);
        [PreserveSig] int KsEvent(IntPtr ksEvent, uint eventLength, IntPtr eventData, uint dataLength, out uint bytesReturned);
    }
}

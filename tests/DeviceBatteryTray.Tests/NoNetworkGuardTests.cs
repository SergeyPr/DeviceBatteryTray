using System.Reflection;
using System.Runtime.InteropServices;

namespace DeviceBatteryTray.Tests;

/// <summary>
/// Security guard: the app must not be able to talk to the network or start other programs.
/// Fails the build's test run if a networking/process assembly or a networking DLL import appears.
/// </summary>
[TestClass]
public sealed class NoNetworkGuardTests
{
    private static readonly Assembly App = typeof(DeviceBatteryTray.Battery.BatteryPoller).Assembly;

    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "System.Net", // Http, Sockets, WebClient, NetworkInformation, ...
        "System.Diagnostics.Process",
        "System.ServiceModel",
    ];

    // The Microsoft Windows SDK projection (Microsoft.Windows.SDK.NET, WinRT.Runtime) is allowed as an assembly;
    // which of its namespaces the app may touch is checked by ReferencesOnlyAllowedWinRtNamespaces.

    private static readonly HashSet<string> AllowedNativeLibraries = new(StringComparer.OrdinalIgnoreCase)
    {
        "cfgmgr32.dll", "hid.dll", "kernel32.dll", "user32.dll", "shell32.dll",
    };

    [TestMethod]
    public void ReferencesNoNetworkOrProcessAssemblies()
    {
        string[] offending = App.GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(name => ForbiddenAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        Assert.AreEqual(0, offending.Length, "forbidden references: " + string.Join(", ", offending));
    }

    /// <summary>
    /// WinRT exposes its own networking (Windows.Web.Http, Windows.Networking.Sockets) that bypasses System.Net,
    /// so the app may only reference the WinRT namespaces it needs for Bluetooth LE advertisements.
    /// </summary>
    private static readonly HashSet<string> AllowedWinRtNamespaces = new(StringComparer.Ordinal)
    {
        "Windows.Devices.Bluetooth",
        "Windows.Devices.Bluetooth.Advertisement",
        "Windows.Foundation",
        "Windows.Foundation.Collections",
        "Windows.Storage.Streams",
    };

    [TestMethod]
    public void ReferencesOnlyAllowedWinRtNamespaces()
    {
        using var stream = File.OpenRead(App.Location);
        using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
        System.Reflection.Metadata.MetadataReader metadata = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);

        var winRt = new HashSet<string>(StringComparer.Ordinal);
        foreach (System.Reflection.Metadata.TypeReferenceHandle handle in metadata.TypeReferences)
        {
            System.Reflection.Metadata.TypeReference type = metadata.GetTypeReference(handle);
            string ns = metadata.GetString(type.Namespace);
            if (ns == "Windows" || ns.StartsWith("Windows.", StringComparison.Ordinal))
            {
                winRt.Add(ns);
            }
        }

        Assert.IsTrue(winRt.Count > 0, "the scan should see the Bluetooth LE types the app uses");
        string[] offending = winRt.Where(ns => !AllowedWinRtNamespaces.Contains(ns)).Order().ToArray();
        Assert.AreEqual(0, offending.Length, "forbidden WinRT namespaces: " + string.Join(", ", offending));
    }

    [TestMethod]
    public void ImportsOnlyAllowedNativeLibraries()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                                 BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var imports = App.GetTypes()
            .SelectMany(t => t.GetMethods(all))
            .Where(m => (m.Attributes & MethodAttributes.PinvokeImpl) != 0)
            .Select(m => (Method: m, Import: m.GetCustomAttribute<DllImportAttribute>()))
            .ToList();

        Assert.IsTrue(imports.Count > 0, "the scan should see the app's P/Invokes");
        foreach (var (method, import) in imports)
        {
            Assert.IsNotNull(import, method.Name);
            string library = import.Value.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? import.Value : import.Value + ".dll";
            Assert.IsTrue(AllowedNativeLibraries.Contains(library), $"{method.DeclaringType?.Name}.{method.Name} imports {library}");
        }
    }

    [TestMethod]
    public void NativeLibrariesLoadFromSystem32Only()
    {
        var attribute = App.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>();
        Assert.IsNotNull(attribute);
        Assert.AreEqual(DllImportSearchPath.System32, attribute.Paths);
    }
}

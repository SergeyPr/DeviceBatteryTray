using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using DeviceBatteryTray.Battery;

namespace DeviceBatteryTray.Tests;

/// <summary>
/// Security guard: only the Switch Pro and Keychron request implementations may write to devices.
/// Fails if any other code writes to a stream or file handle, or if the app imports a native write function.
/// </summary>
[TestClass]
public sealed class DeviceWriteGuardTests
{
    private static readonly Assembly App = typeof(BatteryPoller).Assembly;
    private static readonly Type[] AllowedWriters = [typeof(SwitchProSource), typeof(KeychronM6BatteryEndpoint)];

    private static readonly string[] ForbiddenImports =
        ["WriteFile", "WriteFileEx", "DeviceIoControl", "HidD_SetFeature", "HidD_SetOutputReport"];

    [TestMethod]
    public void ImportsNoDeviceWriteFunctions()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                                 BindingFlags.DeclaredOnly;
        string[] offending = App.GetTypes()
            .SelectMany(t => t.GetMethods(all))
            .Where(m => (m.Attributes & MethodAttributes.PinvokeImpl) != 0)
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.EntryPoint ?? m.Name)
            .Where(name => ForbiddenImports.Any(f => name.StartsWith(f, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        Assert.AreEqual(0, offending.Length, "forbidden imports: " + string.Join(", ", offending));
    }

    [TestMethod]
    public void OnlyApprovedBatteryRequestSourcesWriteToStreams()
    {
        var writers = new List<(Type Type, string Method)>();
        foreach (Type type in App.GetTypes())
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                                     BindingFlags.Instance | BindingFlags.DeclaredOnly;
            IEnumerable<MethodBase> methods = type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all));
            foreach (MethodBase method in methods)
            {
                if (CallsStreamWrite(method))
                {
                    writers.Add((Outermost(type), method.Name));
                }
            }
        }

        foreach (Type allowed in AllowedWriters)
        {
            Assert.IsTrue(writers.Any(w => w.Type == allowed), $"the scan should see the write in {allowed.Name}");
        }

        string[] offending = writers.Where(w => !AllowedWriters.Contains(w.Type))
            .Select(w => $"{w.Type.FullName}.{w.Method}").ToArray();
        Assert.AreEqual(0, offending.Length, "stream writes outside approved sources: " + string.Join(", ", offending));
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is Type outer)
        {
            type = outer;
        }

        return type;
    }

    /// <summary>True if the method's IL calls Stream.Write* / BeginWrite or RandomAccess.Write*.</summary>
    private static bool CallsStreamWrite(MethodBase method)
    {
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
        {
            return false;
        }

        for (int i = 0; i < il.Length;)
        {
            OpCode op = il[i] == 0xFE ? TwoByte[il[i + 1]] : OneByte[il[i]];
            i += op.Size;
            if (op.OperandType == OperandType.InlineMethod)
            {
                MethodBase? target = Resolve(method, BitConverter.ToInt32(il, i));
                if (target?.DeclaringType is Type declaring && IsWrite(declaring, target.Name))
                {
                    return true;
                }
            }

            i += OperandSize(op.OperandType, il, i);
        }

        return false;
    }

    private static bool IsWrite(Type declaring, string name) =>
        (typeof(Stream).IsAssignableFrom(declaring) &&
         (name.StartsWith("Write", StringComparison.Ordinal) || name == "BeginWrite")) ||
        (declaring == typeof(RandomAccess) && name.StartsWith("Write", StringComparison.Ordinal));

    private static MethodBase? Resolve(MethodBase method, int token)
    {
        try
        {
            Type[]? typeArgs = method.DeclaringType is { IsGenericType: true } t ? t.GetGenericArguments() : null;
            Type[]? methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
            return method.Module.ResolveMethod(token, typeArgs, methodArgs);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static int OperandSize(OperandType type, byte[] il, int at) => type switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
        _ => 4,
    };

    private static readonly OpCode[] OneByte = new OpCode[0x100];
    private static readonly OpCode[] TwoByte = new OpCode[0x100];

    static DeviceWriteGuardTests()
    {
        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var op = (OpCode)field.GetValue(null)!;
            ushort value = (ushort)op.Value;
            if (op.Size == 1)
            {
                OneByte[value] = op;
            }
            else
            {
                TwoByte[value & 0xFF] = op;
            }
        }
    }
}

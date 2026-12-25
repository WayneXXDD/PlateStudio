using System.Reflection;

namespace PlateStudio;

public class Host : DispatchProxy
{
    private Func<MethodInfo, object?[], object?>? handler;
    protected override object? Invoke(MethodInfo? method, object?[]? arguments) =>
        handler!(method!, arguments ?? []);

    // No game API is run. The real DLL receives mock implementations of its declared interfaces.
    public static void Check(Type plugin)
    {
        var commands = new Dictionary<string,object>();
        var windows = new Dictionary<string,Delegate>();
        var callbacks = new Dictionary<string,Delegate>();
        bool duplicate = false;
        int rounds = 0;
        object Mock(Type type)
        {
            var mock = (Host)Create(type, typeof(Host));
            mock.handler = (method, a) =>
            {
                var id = method.Name;
                switch (id)
                {
                    case "get_ConfigDirectory": return new DirectoryInfo(Path.Combine(Path.GetTempPath(), "PlateStudio-Mock-"+Guid.NewGuid().ToString("N")));
                    case "get_UiBuilder": return builder;
                    case "AddHandler":
                        if ((string)a[0]! != "/platebook") throw new Exception("unexpected command");
                        return !duplicate && commands.TryAdd((string)a[0]!, a[1]!);
                    case "RemoveHandler": return commands.Remove((string)a[0]!);
                    case "RegisterListener":
                        if ((string)a[1]! != "BannerEditor") throw new Exception("unexpected listener");
                        callbacks.Add(a[0]!.ToString()!, (Delegate)a[2]!);
                        return null;
                    case "UnregisterListener":
                        if (!callbacks.Remove(a[0]!.ToString()!, out var registered) || registered != (Delegate)a[2]!)
                            throw new Exception("listener mismatch");
                        return null;
                    default:
                        if (id.StartsWith("add_"))
                        {
                            windows.Add(id[4..], (Delegate)a[0]!);
                            return null;
                        }
                        if (id.StartsWith("remove_"))
                        {
                            if (!windows.Remove(id[7..], out var clicked) || clicked != (Delegate)a[0]!)
                                throw new Exception("UI delegate mismatch");
                            return null;
                        }
                        throw new NotSupportedException(type + " " + id);
                }
            };
            return mock;
        }
        var ctor = plugin.GetConstructors().Single();
        var types = ctor.GetParameters().Select(p=>p.ParameterType).ToArray();
        var args = types.Select(Mock).ToArray();
        builder = Mock(types[0].GetProperty("UiBuilder")!.PropertyType);
        for(int i=0;i<4;i++)
        {
            duplicate = i == 2;
            try
            {
                using var entryPoint = (IDisposable)ctor.Invoke(args);
                if (duplicate || commands.Count != 1 || callbacks.Count != 2 || windows.Count != 3)
                    throw new Exception("registration");
                var command = commands["/platebook"];
                var invoke = (Delegate)command.GetType().GetProperty("Handler")!.GetValue(command)!;
                invoke.DynamicInvoke("/platebook","");
                invoke.DynamicInvoke("/platebook","");
                windows["OpenMainUi"].DynamicInvoke();
                windows["OpenConfigUi"].DynamicInvoke();
            }
            catch (TargetInvocationException ex) when (duplicate && ex.InnerException is InvalidOperationException) { }
            if(commands.Count != 0 || callbacks.Count != 0 || windows.Count != 0)
                throw new Exception("remaining callbacks");
            rounds++;
        }
        builder = null;
        Console.WriteLine($"PASS {rounds} constructor/command/unload tests including command conflict.");
    }
    private static object? builder;
}

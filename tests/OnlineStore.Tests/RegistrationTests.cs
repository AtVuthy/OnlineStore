using System.Reflection;
using OnlineStore.Services;

namespace OnlineStore.Tests;

/// <summary>
/// A page fails with "unable to resolve service" when a controller asks for a service that Program.cs never registered, and unit tests
/// that build the service by hand don't notice. This test reads every controller's constructor and checks each of the shop's own services is registered.
/// </summary>
public class RegistrationTests
{
    private static string ProgramText()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Program.cs"))) dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir ?? throw new FileNotFoundException("Program.cs"), "Program.cs"));
    }

    [Fact]
    public void Every_service_a_controller_or_service_needs_is_registered_in_Program_cs()
    {
        var program = ProgramText();
        var asm = typeof(IOrderService).Assembly;
        var consumers = asm.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && (t.Name.EndsWith("Controller") || t.Namespace == "OnlineStore.Services"));
        var missing = new SortedSet<string>();
        foreach (var t in consumers)
            foreach (var ctor in t.GetConstructors())
                foreach (var p in ctor.GetParameters())
                {
                    var type = p.ParameterType;
                    if (!type.IsInterface || type.Namespace is not ("OnlineStore.Services" or "OnlineStore.Services.Payments") || type.IsGenericType) continue;
                    // Registered as AddXxx<IThing, Impl>, AddXxx<IThing>(...) or with the interface named on the same line.
                    if (!program.Contains(type.Name + ",") && !program.Contains(type.Name + ">") && !program.Contains("<" + type.Name)) missing.Add($"{type.Name} (needed by {t.Name})");
                }
        Assert.True(missing.Count == 0, "Not registered in Program.cs: " + string.Join("; ", missing));
    }
}

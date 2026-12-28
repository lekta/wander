using System.Reflection;

namespace Wander.Core.Tests;

/// <summary>
/// "Core without Windows and UI" (ARCHITECTURE, the rules of code), asked
/// of the compiled assembly: no reference to WPF, WinForms, the platform
/// project or the registry; no P/Invoke; no COM import. The project file
/// already keeps <c>System.Windows</c> out (it targets plain net10.0) -
/// this keeps out what the compiler lets through.
/// </summary>
public class CoreLayerTests {
    private static readonly Assembly _core = typeof(ServiceLocator).Assembly;

    private static readonly string[] _forbidden = {
        "PresentationCore", "PresentationFramework", "WindowsBase", "System.Xaml", "System.Windows",
        "System.Drawing", "Microsoft.Win32.Registry", "Microsoft.Windows", "Wander.Platform", "Wander.App",
        "Microsoft.Web.WebView2",
    };


    [Fact]
    public void Core_ReferencesNothingOfWindowsOrTheUi() {
        var bad = _core.GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(name => _forbidden.Any(f => name.StartsWith(f, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        Assert.True(bad.Count == 0, "Wander.Core references: " + string.Join(", ", bad));
    }

    [Fact]
    public void Core_DeclaresNoPInvokeAndNoComImport() {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var bad = new List<string>();
        foreach (var type in _core.GetTypes()) {
            if (type.IsImport) {
                bad.Add($"{type.FullName} (COM import)");
            }
            foreach (var method in type.GetMethods(all)) {
                // DllImport is the flag; LibraryImport generates a method that carries it too.
                if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0) {
                    bad.Add($"{type.FullName}.{method.Name} (P/Invoke)");
                }
            }
        }

        Assert.True(bad.Count == 0, "the interface goes to Core, the call to Wander.Platform.Windows: " + string.Join(", ", bad));
    }
}

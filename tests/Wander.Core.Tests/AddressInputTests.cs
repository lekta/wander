using Wander.Core.Navigation;

namespace Wander.Core.Tests;

public class AddressInputTests {
    private static readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase) {
        ["USERPROFILE"] = @"C:\Users\me",
        ["TEMP"] = @"C:\Users\me\AppData\Local\Temp",
        ["APPDATA"] = @"C:\Users\me\AppData\Roaming",
        ["SystemDrive"] = "C:",
        ["Empty"] = "",
    };


    [Theory]
    [InlineData(@"%USERPROFILE%", @"C:\Users\me")]
    [InlineData(@"%userprofile%", @"C:\Users\me")]
    [InlineData(@"  %TEMP%  ", @"C:\Users\me\AppData\Local\Temp")]
    [InlineData(@"%TEMP%\foo", @"C:\Users\me\AppData\Local\Temp\foo")]
    [InlineData(@"%APPDATA%\..", @"C:\Users\me\AppData")]
    [InlineData(@"%APPDATA%\..\Local\.\Temp", @"C:\Users\me\AppData\Local\Temp")]
    [InlineData(@"%SystemDrive%\Users", @"C:\Users")]
    [InlineData(@"%USERPROFILE%\%NOPE%", @"C:\Users\me\%NOPE%")]
    public void AVariable_IsReplacedByItsValue(string typed, string expected) {
        Assert.Equal(expected, Resolve(typed));
    }

    /// <summary>A name nobody set stays as typed: a path that does not exist.</summary>
    [Theory]
    [InlineData(@"%NOPE%")]
    [InlineData(@"%NOPE%\foo")]
    [InlineData(@"%Empty%\foo")]
    [InlineData(@"%%")]
    [InlineData(@"C:\100%")]
    [InlineData(@"C:\50% off\100% sure")]
    public void AnUnknownName_StaysAsTyped(string typed) {
        Assert.Equal(typed, Resolve(typed));
    }

    /// <summary>A percent that opens no name does not hide the name after it.</summary>
    [Fact]
    public void APercentInAName_LeavesTheVariableAfterIt() {
        Assert.Equal(@"C:\Users\me\AppData\Local\Temp\50%", Resolve(@"%TEMP%\50%"));
        Assert.Equal(@"50%C:\Users\me", Resolve(@"50%%USERPROFILE%"));
    }

    /// <summary>What was typed without a variable is not rewritten: shell places, archives, relative text.</summary>
    [Theory]
    [InlineData(@"C:\A\..\B")]
    [InlineData(@"shell:RecycleBinFolder")]
    [InlineData(@"\\server\share\folder")]
    public void APathWithoutVariables_IsLeftAlone(string typed) {
        Assert.Equal(typed, Resolve(typed));
    }


    private static string Resolve(string typed) {
        return AddressInput.Resolve(typed, name => _variables.GetValueOrDefault(name));
    }
}

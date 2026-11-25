using Xunit;

namespace PayrollEngine.Lex.Tests;

/// <summary>Fact that runs on Windows only, e.g. where an open file blocks renaming its folder</summary>
internal sealed class WindowsFactAttribute : FactAttribute
{
    public override string Skip
    {
        get => base.Skip ?? (OperatingSystem.IsWindows() ? null : "Windows only.");
        set => base.Skip = value;
    }
}

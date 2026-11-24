namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Kind of an installable package; selects the folder of the package store
/// </summary>
public enum PackageKind
{
    /// <summary>Lex package (<c>.lexpkg</c>), folder <c>lex/</c></summary>
    Lex,

    /// <summary>MCP server package (<c>.mcppkg</c>), folder <c>mcp/</c></summary>
    McpServer
}


// ReSharper disable CommentTypo

namespace PayrollEngine.Lex;

/// <summary>Scale word or unit word of a language with its factor (<c>Mio.</c> = 1,000,000, <c>cents</c> = 0.01)</summary>
internal sealed class LanguageScale
{
    /// <summary>Scale word</summary>
    public string Word { get; init; }

    /// <summary>Factor of the scale word</summary>
    public decimal Factor { get; init; }
}

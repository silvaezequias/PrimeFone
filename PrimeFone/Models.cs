using System.Windows;
using System.Windows.Media;
using PrimeFone.Services;

namespace PrimeFone;

/// <summary>A row of the Registros list: a day header or a call.</summary>
public abstract class LogRow
{
    public abstract bool IsHeader { get; }
}

public sealed class LogHeader : LogRow
{
    public override bool IsHeader => true;
    public string Text { get; init; } = "";
}

public sealed class LogEntry : LogRow
{
    public override bool IsHeader => false;
    public required CallRecord Record { get; init; }
    public required string Glyph { get; init; }
    public required Brush GlyphBrush { get; init; }
    public required string Title { get; init; }
    public required Brush GlyphBack { get; init; }
    public required FontWeight TitleWeight { get; init; }
    public required string Subtitle { get; init; }
    public required string Time { get; init; }
}

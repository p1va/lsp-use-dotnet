using System.Text.Json.Serialization;

namespace LspUse.Application.Models;

public record GoToRequest
{
    public required string FilePath { get; init; }
    public required EditorPosition Position { get; init; }
}

public record CursorInfo
{
    public required string DebugContext { get; init; }
    public required string SymbolName { get; init; }
}

public record GoToSuccess
{
    public required IEnumerable<SymbolLocation> Locations { get; init; }
    public required string DebugContext { get; init; }
    public required string SymbolName { get; init; }
}

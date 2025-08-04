using System.ComponentModel;
using System.Text;
using LspUse.Application;
using LspUse.Application.Models;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OneOf;

namespace LspUse.McpServer.Tools;

[McpServerToolType]
public static class InspectTool
{
    private const string ToolName = "inspect";
    private const string ToolTitle = "Inspect Symbol";

    private const string ToolDescription =
        "Comprehensive symbol inspection tool that provides context, documentation, and all navigation results for a symbol in one unified view";

    private const string ToolArgDescFilePath =
        "The path of the file which contains the symbol to inspect";

    private const string ToolArgDescLine =
        "The line number at which the symbol is located (1-based)";

    private const string ToolArgDescCharacter =
        "The character number at which the symbol is located (1-based)";

    [McpServerTool(Name = ToolName, Title = ToolTitle, UseStructuredContent = false)]
    [Description(ToolDescription)]
    public static async Task<IEnumerable<TextContentBlock>> InspectAsync(
        IApplicationService service, ILoggerFactory loggerFactory,
        [Description(ToolArgDescFilePath)] string file, [Description(ToolArgDescLine)] uint line,
        [Description(ToolArgDescCharacter)] uint character,
        CancellationToken cancellationToken = default)
    {
        var logger = loggerFactory.CreateLogger(ToolName);
        var results = new List<TextContentBlock>();

        logger.LogInformation("Inspecting symbol in {File} at {Line}:{Character}", file, line, character);

        var request = new GoToRequest
        {
            FilePath = file,
            Position = new EditorPosition
            {
                Line = line,
                Character = character
            }
        };

        // Track symbol context and results
        string? symbolName = null;
        string? debugContext = null;
        var definitionResults = new List<SymbolLocation>();
        var typeDefinitionResults = new List<SymbolLocation>();
        var implementationResults = new List<SymbolLocation>();
        string? hoverContent = null;

        // 1. Get symbol context from definition (this gives us symbol name and context)
        try
        {
            var definitionResult = await service.GoToDefinitionAsync(request, cancellationToken);
            _ = definitionResult.Match<object?>(
                success =>
                {
                    symbolName = success.SymbolName;
                    debugContext = success.DebugContext;
                    definitionResults.AddRange(success.Locations);
                    return null;
                },
                error =>
                {
                    logger.LogWarning("Go to definition failed: {Message}", error.Message);
                    return null;
                }
            );
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception during go to definition");
        }

        // 2. Get hover information
        try
        {
            var hoverRequest = new HoverRequest
            {
                FilePath = file,
                Position = new EditorPosition
                {
                    Line = line,
                    Character = character
                }
            };

            var hoverResult = await service.HoverAsync(hoverRequest, cancellationToken);
            _ = hoverResult.Match<object?>(
                success =>
                {
                    hoverContent = success.Value;
                    return null;
                },
                error =>
                {
                    logger.LogWarning("Hover failed: {Message}", error.Message);
                    return null;
                }
            );
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception during hover");
        }

        // 3. Get type definition
        try
        {
            var typeDefinitionResult = await service.GoToTypeDefinitionAsync(request, cancellationToken);
            _ = typeDefinitionResult.Match<object?>(
                success =>
                {
                    if (symbolName == null) symbolName = success.SymbolName;
                    if (debugContext == null) debugContext = success.DebugContext;
                    typeDefinitionResults.AddRange(success.Locations);
                    return null;
                },
                error =>
                {
                    logger.LogWarning("Go to type definition failed: {Message}", error.Message);
                    return null;
                }
            );
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception during go to type definition");
        }

        // 4. Get implementation
        try
        {
            var implementationResult = await service.GoToImplementationAsync(request, cancellationToken);
            _ = implementationResult.Match<object?>(
                success =>
                {
                    if (symbolName == null) symbolName = success.SymbolName;
                    if (debugContext == null) debugContext = success.DebugContext;
                    implementationResults.AddRange(success.Locations);
                    return null;
                },
                error =>
                {
                    logger.LogWarning("Go to implementation failed: {Message}", error.Message);
                    return null;
                }
            );
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception during go to implementation");
        }

        // Build Context Block (always present)
        var relativeFile = GetRelativeFilePath(file);
        var finalSymbolName = symbolName ?? "unknown";
        
        // Extract just the cursor context line (skip the position info from debugContext)
        var cursorContext = "Unable to read context";
        if (!string.IsNullOrWhiteSpace(debugContext))
        {
            var lines = debugContext.Split('\n');
            if (lines.Length >= 2)
            {
                // Second line contains the cursor context (first line is position info we already show)
                cursorContext = lines[1].TrimStart();
            }
        }
        
        var contextBlock = $"Inspecting symbol '{finalSymbolName}' in file: {relativeFile}\n    Position: @{line}:{character}\n    Cursor: {cursorContext}";
        results.Add(new TextContentBlock { Text = contextBlock });

        // Build Documentation Block (if hover content exists)
        if (!string.IsNullOrWhiteSpace(hoverContent))
        {
            var docBlock = $"Documentation for '{finalSymbolName}':\n{hoverContent}";
            results.Add(new TextContentBlock { Text = docBlock });
        }

        // Build Navigation Blocks (only if results exist)
        if (definitionResults.Any())
        {
            results.Add(BuildNavigationBlock("Definitions", definitionResults, finalSymbolName));
        }

        if (typeDefinitionResults.Any())
        {
            results.Add(BuildNavigationBlock("Type definitions", typeDefinitionResults, finalSymbolName));
        }

        if (implementationResults.Any())
        {
            results.Add(BuildNavigationBlock("Implementations", implementationResults, finalSymbolName));
        }

        var totalResults = definitionResults.Count + typeDefinitionResults.Count + implementationResults.Count;
        logger.LogInformation("Inspect returning {Count} total navigation results for symbol '{Symbol}'", totalResults, finalSymbolName);

        return results;
    }

    private static TextContentBlock BuildNavigationBlock(string blockType, List<SymbolLocation> locations, string symbolName)
    {
        var fileGroups = locations.GroupBy(l => l.FilePath?.ToString() ?? "Unknown")
                                 .OrderBy(g => GetRelativeFilePath(g.Key))
                                 .ToList();

        var sb = new StringBuilder();
        sb.AppendLine($"Found {locations.Count} {blockType.ToLower()} for '{symbolName}':");

        foreach (var fileGroup in fileGroups)
        {
            var filePath = GetRelativeFilePath(fileGroup.Key);
            var locationsInFile = fileGroup.OrderBy(l => l.StartLine).ToList();

            foreach (var location in locationsInFile)
            {
                var line = location.StartLine ?? 0;
                var character = location.StartCharacter ?? 0;

                sb.AppendLine($"  {filePath}:{line}:{character}");

                if (!string.IsNullOrWhiteSpace(location.Text))
                {
                    sb.AppendLine($"    Code: {location.Text.Trim()}");
                }
            }
        }

        return new TextContentBlock { Text = sb.ToString().TrimEnd() };
    }

    private static string GetRelativeFilePath(string filePath)
    {
        try
        {
            var currentDirectory = Directory.GetCurrentDirectory();
            var uri = new Uri(filePath);
            var localPath = uri.LocalPath;
            
            // Only make paths relative if they're within the workspace
            // Otherwise keep absolute for navigation functionality
            if (localPath.StartsWith(currentDirectory, StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetRelativePath(currentDirectory, localPath);
            }
            
            // For external files, return the full absolute path for navigation
            return localPath;
        }
        catch
        {
            return filePath;
        }
    }
}
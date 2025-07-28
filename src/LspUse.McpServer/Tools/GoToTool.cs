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
public static class GoToTool
{
    private const string ToolName = "go_to";
    private const string ToolTitle = "GoTo (Unified Navigation)";

    private const string ToolDescription =
        "Unified navigation tool that performs all go-to operations (definition, type definition, implementation) for a symbol and returns separate text blocks for each type of navigation result found";

    private const string ToolArgDescFilePath =
        "The path of the file which contains the symbol to navigate from";

    private const string ToolArgDescLine =
        "The line number at which the symbol is located (1-based)";

    private const string ToolArgDescCharacter =
        "The character number at which the symbol is located (1-based)";

    [McpServerTool(Name = ToolName, Title = ToolTitle, UseStructuredContent = false)]
    [Description(ToolDescription)]
    public static async Task<IEnumerable<TextContentBlock>> GoToAsync(
        IApplicationService service, ILoggerFactory loggerFactory,
        [Description(ToolArgDescFilePath)] string file, [Description(ToolArgDescLine)] uint line,
        [Description(ToolArgDescCharacter)] uint character,
        CancellationToken cancellationToken = default)
    {
        var logger = loggerFactory.CreateLogger(ToolName);
        var results = new List<TextContentBlock>();

        logger.LogInformation("Unified GoTo for {File} at {Line}:{Character}", file, line, character);

        var request = new GoToRequest
        {
            FilePath = file,
            Position = new EditorPosition
            {
                Line = line,
                Character = character
            }
        };

        // Track results for overview
        var totalDefinitions = 0;
        var totalTypeDefinitions = 0;
        var totalImplementations = 0;
        string? symbolName = null;
        string? debugContext = null;

        // Collect all results first
        var definitionResults = new List<SymbolLocation>();
        var typeDefinitionResults = new List<SymbolLocation>();
        var implementationResults = new List<SymbolLocation>();

        // 1. Go to Definition
        try
        {
            var definitionResult = await service.GoToDefinitionAsync(request, cancellationToken);
            _ = definitionResult.Match<object?>(
                success =>
                {
                    symbolName = success.SymbolName;
                    debugContext = success.DebugContext;
                    definitionResults.AddRange(success.Locations);
                    totalDefinitions = definitionResults.Count;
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

        // 2. Go to Type Definition
        try
        {
            var typeDefinitionResult = await service.GoToTypeDefinitionAsync(request, cancellationToken);
            _ = typeDefinitionResult.Match<object?>(
                success =>
                {
                    if (symbolName == null) symbolName = success.SymbolName;
                    if (debugContext == null) debugContext = success.DebugContext;
                    typeDefinitionResults.AddRange(success.Locations);
                    totalTypeDefinitions = typeDefinitionResults.Count;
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

        // 3. Go to Implementation
        try
        {
            var implementationResult = await service.GoToImplementationAsync(request, cancellationToken);
            _ = implementationResult.Match<object?>(
                success =>
                {
                    if (symbolName == null) symbolName = success.SymbolName;
                    if (debugContext == null) debugContext = success.DebugContext;
                    implementationResults.AddRange(success.Locations);
                    totalImplementations = implementationResults.Count;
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

        // Build overview block (always present)
        var totalResults = totalDefinitions + totalTypeDefinitions + totalImplementations;
        var relativeFile = GetRelativeFilePath(file);
        var breakdown = new List<string>();
        
        if (totalDefinitions > 0) 
            breakdown.Add($"{totalDefinitions} definition{(totalDefinitions != 1 ? "s" : "")}");
        if (totalTypeDefinitions > 0) 
            breakdown.Add($"{totalTypeDefinitions} type definition{(totalTypeDefinitions != 1 ? "s" : "")}");
        if (totalImplementations > 0) 
            breakdown.Add($"{totalImplementations} implementation{(totalImplementations != 1 ? "s" : "")}");

        var breakdownText = breakdown.Any() ? $"Breakdown: {string.Join(", ", breakdown)}" : "No navigation results found";
        var finalSymbolName = symbolName ?? "unknown";
        var finalDebugContext = debugContext ?? $"  Cursor @{line}:{character}\n  Unable to read context";
        
        var overview = $"Navigation results for symbol '{finalSymbolName}' in file: {relativeFile}\nFound {totalResults} navigation result{(totalResults != 1 ? "s" : "")} at {line}:{character}\n{finalDebugContext}\n{breakdownText}";
        
        results.Add(new TextContentBlock { Text = overview });

        // Add definition block (only if results exist)
        if (totalDefinitions > 0)
        {
            results.Add(BuildDefinitionBlock(definitionResults, finalSymbolName));
        }

        // Add type definition block (only if results exist)
        if (totalTypeDefinitions > 0)
        {
            results.Add(BuildTypeDefinitionBlock(typeDefinitionResults, finalSymbolName));
        }

        // Add implementation block (only if results exist)
        if (totalImplementations > 0)
        {
            results.Add(BuildImplementationBlock(implementationResults, finalSymbolName));
        }

        logger.LogInformation("Unified GoTo returning {Count} total navigation results", totalResults);

        return results;
    }

    private static TextContentBlock BuildDefinitionBlock(List<SymbolLocation> definitions, string symbolName)
    {
        var fileGroups = definitions.GroupBy(d => d.FilePath?.ToString() ?? "Unknown")
                                   .OrderBy(g => GetRelativeFilePath(g.Key))
                                   .ToList();

        var sb = new StringBuilder();
        sb.AppendLine($"Definitions for '{symbolName}' ({definitions.Count} definition{(definitions.Count != 1 ? "s" : "")}):");

        foreach (var fileGroup in fileGroups)
        {
            var filePath = GetRelativeFilePath(fileGroup.Key);
            var definitionsInFile = fileGroup.OrderBy(d => d.StartLine).ToList();

            sb.AppendLine($"{filePath} ({definitionsInFile.Count} definition{(definitionsInFile.Count != 1 ? "s" : "")})");

            foreach (var definition in definitionsInFile)
            {
                var line = definition.StartLine ?? 0;
                var character = definition.StartCharacter ?? 0;

                sb.Append($"  {line}:{character}");

                if (!string.IsNullOrWhiteSpace(definition.Text))
                {
                    sb.Append($" - {definition.Text.Trim()}");
                }
                sb.AppendLine();
            }
        }

        return new TextContentBlock { Text = sb.ToString().TrimEnd() };
    }

    private static TextContentBlock BuildTypeDefinitionBlock(List<SymbolLocation> typeDefinitions, string symbolName)
    {
        var fileGroups = typeDefinitions.GroupBy(d => d.FilePath?.ToString() ?? "Unknown")
                                       .OrderBy(g => GetRelativeFilePath(g.Key))
                                       .ToList();

        var sb = new StringBuilder();
        sb.AppendLine($"Type definitions for '{symbolName}' ({typeDefinitions.Count} type definition{(typeDefinitions.Count != 1 ? "s" : "")}):");

        foreach (var fileGroup in fileGroups)
        {
            var filePath = GetRelativeFilePath(fileGroup.Key);
            var typeDefinitionsInFile = fileGroup.OrderBy(d => d.StartLine).ToList();

            sb.AppendLine($"{filePath} ({typeDefinitionsInFile.Count} type definition{(typeDefinitionsInFile.Count != 1 ? "s" : "")})");

            foreach (var typeDefinition in typeDefinitionsInFile)
            {
                var line = typeDefinition.StartLine ?? 0;
                var character = typeDefinition.StartCharacter ?? 0;

                sb.Append($"  {line}:{character}");

                if (!string.IsNullOrWhiteSpace(typeDefinition.Text))
                {
                    sb.Append($" - {typeDefinition.Text.Trim()}");
                }
                sb.AppendLine();
            }
        }

        return new TextContentBlock { Text = sb.ToString().TrimEnd() };
    }

    private static TextContentBlock BuildImplementationBlock(List<SymbolLocation> implementations, string symbolName)
    {
        var fileGroups = implementations.GroupBy(d => d.FilePath?.ToString() ?? "Unknown")
                                       .OrderBy(g => GetRelativeFilePath(g.Key))
                                       .ToList();

        var sb = new StringBuilder();
        sb.AppendLine($"Implementations for '{symbolName}' ({implementations.Count} implementation{(implementations.Count != 1 ? "s" : "")}):");

        foreach (var fileGroup in fileGroups)
        {
            var filePath = GetRelativeFilePath(fileGroup.Key);
            var implementationsInFile = fileGroup.OrderBy(d => d.StartLine).ToList();

            sb.AppendLine($"{filePath} ({implementationsInFile.Count} implementation{(implementationsInFile.Count != 1 ? "s" : "")})");

            foreach (var implementation in implementationsInFile)
            {
                var line = implementation.StartLine ?? 0;
                var character = implementation.StartCharacter ?? 0;

                sb.Append($"  {line}:{character}");

                if (!string.IsNullOrWhiteSpace(implementation.Text))
                {
                    sb.Append($" - {implementation.Text.Trim()}");
                }
                sb.AppendLine();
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
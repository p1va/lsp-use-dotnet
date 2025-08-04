using LspUse.LanguageServerClient.Models;
using Xunit.Abstractions;

namespace LspUse.TestHarness.Typescript;

public class TypescriptLspTests
{
    private readonly ITestOutputHelper _output;

    public TypescriptLspTests(ITestOutputHelper output) => _output = output;

    [Fact(DisplayName = "didOpen + wait for diagnostics")]
    public async Task TypescriptDiagnosticsPush()
    {
        // Use a file that's actually part of the project instead of TestSources
        //var fileUri = new Uri("/path/to/file.ts");
        var fileUri = new Uri("/home/truelayer/Repo/app-link-explorer/app/actions.ts");

        await using var ctx = await TypescriptLspTestHelpers.StartAsync(_output);

        // Open the file with an intentional error
        var text = await File.ReadAllTextAsync(fileUri.LocalPath);

        await ctx.Client.DidOpenAsync(new DidOpenTextDocumentParams
            {
                TextDocument = new TextDocumentItem
                {
                    Uri = fileUri,
                    LanguageId = "typescript",
                    Version = 1,
                    Text = text,
                },
            }
        );

        await Task.Delay(3_000);

        _output.WriteLine($"Received {ctx.Diagnostics.LatestDiagnostics.Count} diagnostic(s):");

        foreach (var d in ctx.Diagnostics.LatestDiagnostics)
        {
            _output.WriteLine(
                $"--- {d.Value.Diagnostics?.Count() ?? 0} Diagnostics in file {d.Value.Uri}"
            );

            foreach (var c in d.Value?.Diagnostics ?? [])
                _output.WriteLine($"--- [{c.Severity}] {c.Code}: {c.Message}");
        }
    }

    [Fact(DisplayName = "didOpen + search symbol")]
    public async Task TypescriptSearchSymbol()
    {
        // Use a file that's actually part of the project instead of TestSources
        //var fileUri = new Uri("/path/to/file.ts");
        var fileUri = new Uri("/home/truelayer/Repo/app-link-explorer/tailwind.config.ts");

        await using var ctx = await TypescriptLspTestHelpers.StartAsync(_output);

        // Open the file with an intentional error
        var text = await File.ReadAllTextAsync(fileUri.LocalPath);
        await ctx.Client.DidOpenAsync(new DidOpenTextDocumentParams
            {
                TextDocument = new TextDocumentItem
                {
                    Uri = fileUri,
                    LanguageId = "typescript",
                    Version = 1,
                    Text = text,
                },
            }
        );

        await Task.Delay(2_000);

        var response = await ctx.Client.WorkspaceSymbolAsync(new WorkspaceSymbolParams
            {
                Query = "parseAppleApplinksService",
            }
        );
        
        await ctx.Client.DidCloseAsync(new DidCloseTextDocumentParams
            {
                TextDocument = new TextDocumentIdentifier
                {
                    Uri = fileUri
                }
            }
        );

        foreach (var message in ctx.Window.LogMessages)
            _output.WriteLine($"[{message.MessageType}] {message.Message}");

        foreach (var symbol in response)
        {
            _output.WriteLine($"--- {symbol.Name} ---");
            _output.WriteLine($"--- {symbol.Location} ---");
        }
        
        _output.WriteLine($"--- Notifications ---");
        foreach (var n in ctx.Client.UnhandledNotifications.UnhandledNotifications)
        {
            _output.WriteLine($"--- {n.MethodName} ---");
        }
        
        _output.WriteLine($"--- Requests ---");
        foreach (var r in ctx.Client.UnhandledRequests.UnhandledRequests)
        {
            _output.WriteLine($"--- {r.MethodName} ---");
        }
        
        await Task.Delay(2_000);
    }
}

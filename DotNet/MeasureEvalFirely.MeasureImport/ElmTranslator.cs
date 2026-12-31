using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace LantanaGroup.Link.MeasureEvalFirely.MeasureImport;

/// <summary>
/// A library's ELM, with the version and options that the translator recorded in it.
/// </summary>
public sealed record ElmLibrary(string Json, string TranslatorVersion, string TranslatorOptions);

/// <summary>
/// Translates CQL to ELM with the Java translator, which runs in a container so that no Java is needed here.
/// </summary>
public static class ElmTranslator
{
    private const string Image = "link-cql-translator:5.8.0";

    /// <summary>
    /// Translates libraries that may include each other. Fails if any of them has a translation error.
    /// </summary>
    public static async Task<IReadOnlyDictionary<CqlLibrary, ElmLibrary>> TranslateAsync(
        IReadOnlyList<CqlLibrary> libraries,
        CancellationToken cancellationToken)
    {
        await RunDockerAsync(
            ["build", "--quiet", "--tag", Image, Path.Combine(AppContext.BaseDirectory, "Translator")],
            cancellationToken);

        var work = Directory.CreateTempSubdirectory("link-cql-");
        try
        {
            var cql = work.CreateSubdirectory("cql");
            var elm = work.CreateSubdirectory("elm");
            foreach (var library in libraries)
            {
                await File.WriteAllTextAsync(Path.Combine(cql.FullName, library.FileName + ".cql"), library.Cql, cancellationToken);
            }

            var output = await RunDockerAsync(
                ["run", "--rm", "--volume", $"{work.FullName}:/work", Image],
                cancellationToken);

            var translated = new Dictionary<CqlLibrary, ElmLibrary>();
            foreach (var library in libraries)
            {
                var file = Path.Combine(elm.FullName, library.FileName + ".json");
                if (!File.Exists(file))
                {
                    throw new ImportException($"The translator wrote no ELM for {library.FileName}:\n{output}");
                }

                translated[library] = ReadElm(library, await File.ReadAllTextAsync(file, cancellationToken));
            }

            return translated;
        }
        finally
        {
            work.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Checks the translator's own notes in the ELM. The translator can exit normally with errors in the output.
    /// </summary>
    public static ElmLibrary ReadElm(CqlLibrary library, string elmJson)
    {
        using var document = JsonDocument.Parse(elmJson);
        var annotations = document.RootElement.GetProperty("library").TryGetProperty("annotation", out var found)
            ? found.EnumerateArray().ToList()
            : [];

        var errors = annotations.Where(note => Text(note, "type") == "CqlToElmError" && Text(note, "errorSeverity") == "error")
                                .Select(note => $"  line {Text(note, "startLine")}: {Text(note, "message")}")
                                .ToList();
        if (errors.Count > 0)
        {
            throw new ImportException($"{library.FileName} has translation errors:\n{string.Join('\n', errors)}");
        }

        var info = annotations.FirstOrDefault(note => Text(note, "type") == "CqlToElmInfo");
        if (info.ValueKind != JsonValueKind.Object || Text(info, "translatorVersion") is not { Length: > 0 } version)
        {
            throw new ImportException($"The ELM of {library.FileName} does not name its translator.");
        }

        return new ElmLibrary(elmJson, version, $"{Text(info, "translatorOptions")};signatures={Text(info, "signatureLevel")}");
    }

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.ToString() : string.Empty;

    private static async Task<string> RunDockerAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("docker", arguments) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = Process.Start(start) ?? throw new ImportException("Docker could not be started.");

        var output = new StringBuilder();
        process.OutputDataReceived += (_, line) => Append(output, line.Data);
        process.ErrorDataReceived += (_, line) => Append(output, line.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync(cancellationToken);

        return process.ExitCode == 0
            ? output.ToString()
            : throw new ImportException($"docker {start.ArgumentList[0]} failed with exit code {process.ExitCode}:\n{output}");
    }

    // Both streams write here, on different threads.
    private static void Append(StringBuilder output, string? line)
    {
        lock (output)
        {
            output.AppendLine(line);
        }
    }
}

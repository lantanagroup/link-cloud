using System.Diagnostics;
using System.Text;
using FluentAssertions;

namespace UnitTests.LocalDev;

/// <summary>
/// Runs the compose disk-cleanup scripts against a fake docker. The scripts are copied
/// into a temp directory, so the repository .env is never read.
/// </summary>
[Trait("Category", "UnitTests")]
public class DockerComposeDiskCleanupTests
{
    private const string OtherProject = "other-project";
    private const string DotEnvProject = "dotenv-project";
    private const string NeitherProject = "not-this-project";

    [RequiresPwshFact]
    public void Pwsh_down_passes_volume_flag_and_project_label() => DownPassesVolumeFlag("pwsh");

    [RequiresBashFact]
    public void Bash_down_passes_volume_flag_and_project_label() => DownPassesVolumeFlag("bash");

    [RequiresPwshFact]
    public void Pwsh_noninteractive_run_leaves_the_build_cache() => NonInteractiveLeavesBuildCache("pwsh");

    [RequiresBashFact]
    public void Bash_noninteractive_run_leaves_the_build_cache() => NonInteractiveLeavesBuildCache("bash");

    [RequiresPwshFact]
    public void Pwsh_prune_build_cache_is_opt_in() => PruneBuildCacheIsOptIn("pwsh");

    [RequiresBashFact]
    public void Bash_prune_build_cache_is_opt_in() => PruneBuildCacheIsOptIn("bash");

    [RequiresPwshFact]
    public void Pwsh_skip_build_cache_never_prunes_the_builder() => SkipBuildCacheNeverPrunes("pwsh");

    [RequiresBashFact]
    public void Bash_skip_build_cache_never_prunes_the_builder() => SkipBuildCacheNeverPrunes("bash");

    [RequiresPwshFact]
    public void Pwsh_both_build_cache_flags_are_refused() => BothBuildCacheFlagsAreRefused("pwsh");

    [RequiresBashFact]
    public void Bash_both_build_cache_flags_are_refused() => BothBuildCacheFlagsAreRefused("bash");

    [RequiresPwshFact]
    public void Pwsh_matching_env_and_dotenv_names_do_not_redirect() => MatchingNamesDoNotRedirect("pwsh");

    [RequiresBashFact]
    public void Bash_matching_env_and_dotenv_names_do_not_redirect() => MatchingNamesDoNotRedirect("bash");

    [RequiresPwshFact]
    public void Pwsh_mismatched_project_names_are_refused() => MismatchedNamesAreRefused("pwsh");

    [RequiresBashFact]
    public void Bash_mismatched_project_names_are_refused() => MismatchedNamesAreRefused("bash");

    [RequiresPwshFact]
    public void Pwsh_explicit_directory_name_is_honored() => ExplicitDirectoryNameIsHonored("pwsh");

    [RequiresBashFact]
    public void Bash_explicit_directory_name_is_honored() => ExplicitDirectoryNameIsHonored("bash");

    [RequiresPwshFact]
    public void Pwsh_explicit_dotenv_name_is_honored() => ExplicitDotEnvNameIsHonored("pwsh");

    [RequiresBashFact]
    public void Bash_explicit_dotenv_name_is_honored() => ExplicitDotEnvNameIsHonored("bash");

    [RequiresPwshFact]
    public void Pwsh_explicit_environment_name_is_honored() => ExplicitEnvironmentNameIsHonored("pwsh");

    [RequiresBashFact]
    public void Bash_explicit_environment_name_is_honored() => ExplicitEnvironmentNameIsHonored("bash");

    [RequiresPwshFact]
    public void Pwsh_explicit_name_matching_neither_is_refused() => ExplicitNameMatchingNeitherIsRefused("pwsh");

    [RequiresBashFact]
    public void Bash_explicit_name_matching_neither_is_refused() => ExplicitNameMatchingNeitherIsRefused("bash");

    [RequiresPwshFact]
    public void Pwsh_invalid_explicit_name_is_refused() => InvalidExplicitNameIsRefused("pwsh");

    [RequiresBashFact]
    public void Bash_invalid_explicit_name_is_refused() => InvalidExplicitNameIsRefused("bash");

    [RequiresPwshFact]
    public void Pwsh_dotenv_quotes_export_and_comments_do_not_redirect() => DotEnvParsingDoesNotRedirect("pwsh");

    [RequiresBashFact]
    public void Bash_dotenv_quotes_export_and_comments_do_not_redirect() => DotEnvParsingDoesNotRedirect("bash");

    private static void DownPassesVolumeFlag(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, new Request(SkipBuildCache: true));

        result.ExitCode.Should().Be(0, result.Debug);
        AssertScopedTo(result, fixture.ProjectName, fixture.Root);
        AssertNoBuildCachePrune(result);
        AssertNoForbiddenCommands(result);
    }

    private static void NonInteractiveLeavesBuildCache(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, new Request());

        result.ExitCode.Should().Be(0, result.Debug);
        AssertScopedTo(result, fixture.ProjectName, fixture.Root);
        AssertNoBuildCachePrune(result);
        result.Output.Should().Contain("Build cache left in place.", result.Debug);
        AssertNoForbiddenCommands(result);
    }

    private static void PruneBuildCacheIsOptIn(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, new Request(PruneBuildCache: true));

        result.ExitCode.Should().Be(0, result.Debug);
        AssertScopedTo(result, fixture.ProjectName, fixture.Root);
        var builder = Single(result, "builder", "prune");
        builder.Should().Equal("builder", "prune", "--force", "--keep-storage", "10GB");
        AssertNoForbiddenCommands(result);
    }

    private static void SkipBuildCacheNeverPrunes(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, new Request(SkipBuildCache: true, PruneBuildCache: false));

        result.ExitCode.Should().Be(0, result.Debug);
        AssertScopedTo(result, fixture.ProjectName, fixture.Root);
        AssertNoBuildCachePrune(result);
    }

    private static void BothBuildCacheFlagsAreRefused(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, new Request(SkipBuildCache: true, PruneBuildCache: true));

        result.ExitCode.Should().Be(2, result.Debug);
        result.Output.Should().Contain("only one", result.Debug);
        result.Invocations.Should().BeEmpty(result.Debug);
    }

    private static void MatchingNamesDoNotRedirect(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, new Request(
            SkipBuildCache: true,
            ComposeProjectName: fixture.ProjectName,
            DotEnvBody: "COMPOSE_PROJECT_NAME=" + fixture.ProjectName + "\n"));

        result.ExitCode.Should().Be(0, result.Debug);
        AssertScopedTo(result, fixture.ProjectName, fixture.Root);
        AssertNoForbiddenCommands(result);
    }

    private static void MismatchedNamesAreRefused(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, Mismatch(fixture));

        result.ExitCode.Should().NotBe(0, result.Debug);
        result.Output.Should().Contain("do not agree", result.Debug);
        result.Output.Should().Contain("process environment", result.Debug);
        result.Output.Should().Contain(OtherProject, result.Debug);
        result.Output.Should().Contain(DotEnvProject, result.Debug);
        result.Output.Should().Contain(".env", result.Debug);
        AssertDidNotClean(result);
    }

    private static void ExplicitDirectoryNameIsHonored(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, Mismatch(fixture, fixture.ProjectName));

        result.ExitCode.Should().Be(0, result.Debug);
        AssertScopedTo(result, fixture.ProjectName, fixture.Root);
        AssertProjectFlagNever(result, OtherProject);
        AssertProjectFlagNever(result, DotEnvProject);
    }

    private static void ExplicitDotEnvNameIsHonored(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, Mismatch(fixture, DotEnvProject));

        result.ExitCode.Should().Be(0, result.Debug);
        AssertScopedTo(result, DotEnvProject, fixture.Root);
        AssertProjectFlagNever(result, fixture.ProjectName);
        AssertProjectFlagNever(result, OtherProject);
    }

    private static void ExplicitEnvironmentNameIsHonored(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, Mismatch(fixture, OtherProject));

        result.ExitCode.Should().Be(0, result.Debug);
        AssertScopedTo(result, OtherProject, fixture.Root);
        AssertProjectFlagNever(result, fixture.ProjectName);
        AssertProjectFlagNever(result, DotEnvProject);
    }

    private static void ExplicitNameMatchingNeitherIsRefused(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, Mismatch(fixture, NeitherProject));

        result.ExitCode.Should().Be(2, result.Debug);
        result.Output.Should().Contain("does not match", result.Debug);
        AssertDidNotClean(result);
    }

    private static void InvalidExplicitNameIsRefused(string shell)
    {
        using var fixture = new Fixture();
        var result = fixture.Run(shell, new Request(ProjectName: "Not Valid", SkipBuildCache: true));

        result.ExitCode.Should().Be(2, result.Debug);
        result.Output.Should().Contain("not a valid compose project name", result.Debug);
        AssertDidNotClean(result);
    }

    private static void DotEnvParsingDoesNotRedirect(string shell)
    {
        using var fixture = new Fixture();
        var body = """
            # COMPOSE_PROJECT_NAME=wrong-comment
            COMPOSE_PROJECT_NAME=first-name
            COMPOSE_PROJECT_NAME_EXTRA=nope
            export COMPOSE_PROJECT_NAME = 'from-dotenv' # trailing comment

            """;
        var result = fixture.Run(shell, new Request(DotEnvBody: body));

        result.ExitCode.Should().NotBe(0, result.Debug);
        result.Output.Should().Contain("COMPOSE_PROJECT_NAME: from-dotenv", result.Debug);
        result.Output.Should().NotContain("wrong-comment", result.Debug);
        result.Output.Should().NotContain("first-name", result.Debug);
        result.Output.Should().NotContain("nope", result.Debug);
        AssertDidNotClean(result);
    }

    private static Request Mismatch(Fixture fixture, string? projectName = null) => new(
        SkipBuildCache: true,
        ProjectName: projectName,
        ComposeProjectName: OtherProject,
        DotEnvBody: "COMPOSE_PROJECT_NAME=" + DotEnvProject + "\n");

    private static void AssertScopedTo(RunResult result, string project, string root)
    {
        var folder = Path.GetFileName(root);
        var down = Single(result, "down");
        down.Length.Should().Be(8, result.Debug);
        down[0].Should().Be("compose", result.Debug);
        down[1].Should().Be("-f", result.Debug);
        down[2].Replace('\\', '/').Should().EndWith("/" + folder + "/docker-compose.yml", result.Debug);
        down[3].Should().Be("-p", result.Debug);
        down[4].Should().Be(project, result.Debug);
        down[5].Should().Be("down", result.Debug);
        down[6].Should().Be("-v", result.Debug);
        down[7].Should().Be("--remove-orphans", result.Debug);

        var prune = Single(result, "image", "prune");
        prune.Should().Contain("--force", result.Debug);
        prune.Should().Contain("dangling=true", result.Debug);
        prune.Should().Contain("label=com.docker.compose.project=" + project, result.Debug);
        prune.Should().NotContain("-a", result.Debug);
        prune.Should().NotContain("--all", result.Debug);

        foreach (var invocation in result.Invocations)
        {
            invocation.Should().NotContain("config", result.Debug);
            for (var i = 0; i < invocation.Length - 1; i++)
            {
                if (invocation[i] == "-p")
                {
                    invocation[i + 1].Should().Be(project, result.Debug);
                }
            }
        }

        AssertNoForbiddenCommands(result);
    }

    private static void AssertNoBuildCachePrune(RunResult result)
    {
        result.Invocations.Should().NotContain(invocation =>
            invocation.Length >= 2 && invocation[0] == "builder" && invocation[1] == "prune", result.Debug);
    }

    private static void AssertDidNotClean(RunResult result)
    {
        result.Invocations.Should().NotContain(invocation => invocation.Contains("down"), result.Debug);
        result.Invocations.Should().NotContain(invocation => invocation.Contains("prune"), result.Debug);
    }

    private static void AssertNoForbiddenCommands(RunResult result)
    {
        foreach (var invocation in result.Invocations)
        {
            HasSequence(invocation, "system", "prune").Should().BeFalse(result.Debug);
            HasSequence(invocation, "volume", "prune").Should().BeFalse(result.Debug);
            if (HasSequence(invocation, "image", "prune"))
            {
                invocation.Should().NotContain("-a", result.Debug);
                invocation.Should().NotContain("--all", result.Debug);
            }
        }
    }

    private static void AssertProjectFlagNever(RunResult result, string project)
    {
        foreach (var invocation in result.Invocations)
        {
            for (var i = 0; i < invocation.Length - 1; i++)
            {
                if (invocation[i] == "-p")
                {
                    invocation[i + 1].Should().NotBe(project, result.Debug);
                }
            }
        }
    }

    private static string[] Single(RunResult result, params string[] sequence)
    {
        var matches = result.Invocations.Where(invocation => HasSequence(invocation, sequence)).ToList();
        matches.Count.Should().Be(1, result.Debug);
        return matches[0];
    }

    private static bool HasSequence(IReadOnlyList<string> args, params string[] sequence)
    {
        for (var i = 0; i <= args.Count - sequence.Length; i++)
        {
            var match = true;
            for (var j = 0; j < sequence.Length; j++)
            {
                if (!string.Equals(args[i + j], sequence[j], StringComparison.Ordinal))
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

    private sealed record Request(
        bool SkipBuildCache = false,
        bool PruneBuildCache = false,
        string? ProjectName = null,
        string? ComposeProjectName = null,
        string? DotEnvBody = null);

    private sealed class Fixture : IDisposable
    {
        private readonly string _repoRoot;

        public Fixture()
        {
            _repoRoot = FindRepoRoot();
            var suffix = Guid.NewGuid().ToString("N")[..12];
            Root = Path.Combine(Path.GetTempPath(), "link.cleanup-" + suffix);
            Directory.CreateDirectory(Path.Combine(Root, "Scripts"));
            Directory.CreateDirectory(Path.Combine(Root, "shim"));
            ProjectName = Normalize(Path.GetFileName(Root));
            ProjectName.Should().NotBe(Path.GetFileName(Root));
            ProjectName.Should().MatchRegex("^[a-z0-9][a-z0-9_-]*$");
            File.WriteAllText(Path.Combine(Root, "docker-compose.yml"), "# disk cleanup regression fixture\n");
            File.Copy(Path.Combine(_repoRoot, "Scripts", "docker-compose.disk-cleanup.ps1"), Script("ps1"));
            File.Copy(Path.Combine(_repoRoot, "Scripts", "docker-compose.disk-cleanup.sh"), Script("sh"));
            WriteShim();
        }

        public string Root { get; }

        public string ProjectName { get; }

        public RunResult Run(string shell, Request request)
        {
            var dotEnv = request.DotEnvBody ?? "# COMPOSE_PROJECT_NAME=should-not-be-read\nOTHER_SETTING=example\n";
            File.WriteAllText(Path.Combine(Root, ".env"), dotEnv.Replace("\r\n", "\n", StringComparison.Ordinal), new UTF8Encoding(false));
            var logPath = Path.Combine(Root, "shim-log.txt");
            if (File.Exists(logPath))
            {
                File.Delete(logPath);
            }

            var shellPath = shell == "pwsh" ? CleanupShells.Pwsh : CleanupShells.Bash;
            shellPath.Should().NotBeNull();
            var psi = new ProcessStartInfo
            {
                FileName = shellPath!,
                WorkingDirectory = Root,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            if (shell == "pwsh")
            {
                psi.ArgumentList.Add("-NoProfile");
                psi.ArgumentList.Add("-File");
                psi.ArgumentList.Add(Script("ps1"));
                AddPwshArgs(psi, request);
            }
            else
            {
                psi.ArgumentList.Add(Script("sh"));
                AddBashArgs(psi, request);
            }

            // The shim directory is first on PATH, and DOCKER_HOST does not point at a daemon.
            // A missed shim cannot run the real docker client.
            // On Windows, pwsh resolves docker.exe. A .cmd recorder is not usable here:
            // cmd.exe splits arguments on "=", so the label filter would not be one argument.
            // Bash also needs tr later on PATH. tr lowercases the directory name.
            psi.Environment["PATH"] = DockerPath(shell);
            psi.Environment["DOCKER_SHIM_LOG"] = logPath;
            psi.Environment["DOCKER_HOST"] = OperatingSystem.IsWindows()
                ? "npipe:////./pipe/link-disk-cleanup-not-a-daemon"
                : "unix:///tmp/link-disk-cleanup-not-a-daemon.sock";
            psi.Environment.Remove("DOCKER_CONTEXT");
            psi.Environment.Remove("COMPOSE_FILE");
            psi.Environment.Remove("COMPOSE_PROJECT_NAME");
            if (request.ComposeProjectName is not null)
            {
                psi.Environment["COMPOSE_PROJECT_NAME"] = request.ComposeProjectName;
            }

            using var process = new Process { StartInfo = psi };
            process.Start().Should().BeTrue();
            process.StandardInput.Close();
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                throw new InvalidOperationException("cleanup script timed out\n" + stdoutTask.GetAwaiter().GetResult() + stderrTask.GetAwaiter().GetResult());
            }

            process.WaitForExit();
            var stdout = stdoutTask.GetAwaiter().GetResult();
            var stderr = stderrTask.GetAwaiter().GetResult();
            var log = File.Exists(logPath) ? File.ReadAllText(logPath) : "";
            return new RunResult(process.ExitCode, stdout, stderr, log, Parse(log));
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (IOException)
            {
            }
        }

        private string Script(string extension) => Path.Combine(Root, "Scripts", "docker-compose.disk-cleanup." + extension);

        private string DockerPath(string shell)
        {
            if (shell == "pwsh" && OperatingSystem.IsWindows())
            {
                return CleanupShells.WindowsDockerShimDirectory;
            }

            var shim = Path.Combine(Root, "shim");
            if (shell != "bash")
            {
                return shim;
            }

            // tr is not a builtin. Keep the shim first so `docker` still hits the recorder.
            if (OperatingSystem.IsWindows())
            {
            var bashDirectory = Path.GetDirectoryName(CleanupShells.Bash!)!;
            if (File.Exists(Path.Combine(bashDirectory, "tr.exe")))
            {
                return shim + Path.PathSeparator + bashDirectory;
            }

                var gitUsrBin = Path.Combine(
                Path.GetFullPath(Path.Combine(bashDirectory, "..")),
                    "usr",
                    "bin");
                return shim + Path.PathSeparator + gitUsrBin;
            }

            return shim + Path.PathSeparator + "/usr/bin" + Path.PathSeparator + "/bin";
        }

        private void WriteShim()
        {
            var shimDir = Path.Combine(Root, "shim");
            // Absolute bash. PATH during a run is only this directory, so
            // `#!/usr/bin/env bash` cannot find bash and the shim never starts.
            var bash = """
                #!/bin/bash
                log="${DOCKER_SHIM_LOG:?}"
                {
                  printf '%s\n' '---'
                  printf '%s\n' "$@"
                } >>"$log"
                if [ "${1:-}" = "info" ]; then
                  printf '%s\n' '29.0.0'
                fi
                exit 0

                """;
            var dockerPath = Path.Combine(shimDir, "docker");
            File.WriteAllText(dockerPath, bash.Replace("\r\n", "\n", StringComparison.Ordinal), new UTF8Encoding(false));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(
                    dockerPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            else if (CleanupShells.Bash is not null)
            {
                using var chmod = new Process();
                chmod.StartInfo = new ProcessStartInfo
                {
                    FileName = CleanupShells.Bash,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                };
                chmod.StartInfo.ArgumentList.Add("-c");
                chmod.StartInfo.ArgumentList.Add("chmod +x \"$1\"");
                chmod.StartInfo.ArgumentList.Add("chmod");
                chmod.StartInfo.ArgumentList.Add(dockerPath);
                chmod.Start();
                chmod.WaitForExit(5000);
            }

        }
    }

    private sealed record RunResult(int ExitCode, string Stdout, string Stderr, string Log, IReadOnlyList<string[]> Invocations)
    {
        public string Output => Stdout + "\n" + Stderr;

        public string Debug =>
            "exit " + ExitCode + "\nstdout:\n" + Stdout + "\nstderr:\n" + Stderr + "\nlog:\n" + Log;
    }

    private static IReadOnlyList<string[]> Parse(string log)
    {
        var invocations = new List<string[]>();
        var current = new List<string>();
        foreach (var raw in log.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line == "---")
            {
                if (current.Count > 0)
                {
                    invocations.Add(current.ToArray());
                }

                current = new List<string>();
                continue;
            }

            if (line.Length == 0)
            {
                continue;
            }

            current.Add(line);
        }

        if (current.Count > 0)
        {
            invocations.Add(current.ToArray());
        }

        return invocations;
    }

    private static void AddPwshArgs(ProcessStartInfo psi, Request request)
    {
        if (request.SkipBuildCache)
        {
            psi.ArgumentList.Add("-SkipBuildCache");
        }

        if (request.PruneBuildCache)
        {
            psi.ArgumentList.Add("-PruneBuildCache");
        }

        if (request.ProjectName is not null)
        {
            psi.ArgumentList.Add("-ProjectName");
            psi.ArgumentList.Add(request.ProjectName);
        }
    }

    private static void AddBashArgs(ProcessStartInfo psi, Request request)
    {
        if (request.SkipBuildCache)
        {
            psi.ArgumentList.Add("--skip-build-cache");
        }

        if (request.PruneBuildCache)
        {
            psi.ArgumentList.Add("--prune-build-cache");
        }

        if (request.ProjectName is not null)
        {
            psi.ArgumentList.Add("--project-name");
            psi.ArgumentList.Add(request.ProjectName);
        }
    }

    private static string Normalize(string baseName)
    {
        var chars = baseName.ToLowerInvariant().Where(c =>
            c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-').ToArray();
        return new string(chars);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "docker-compose.yml")) &&
                File.Exists(Path.Combine(dir.FullName, "Scripts", "docker-compose.disk-cleanup.ps1")) &&
                File.Exists(Path.Combine(dir.FullName, "Scripts", "docker-compose.disk-cleanup.sh")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("docker-compose disk cleanup scripts were not found above the test output directory.");
    }
}

internal static class CleanupShells
{
    private static readonly Lazy<string?> PwshPath = new(FindPwsh);
    private static readonly Lazy<string?> BashPath = new(FindBash);

    private static readonly Lazy<string> WindowsShimDirectory = new(PublishWindowsDockerShim);

    public static string? Pwsh => PwshPath.Value;

    public static string? Bash => BashPath.Value;

    public static string WindowsDockerShimDirectory => WindowsShimDirectory.Value;

    private static string PublishWindowsDockerShim()
    {
        // A fixed temp path reused a shim from another run and let two test processes publish into the same folder.
        var root = Path.Combine(
            Path.GetTempPath(),
            "link-disk-cleanup-docker-shim",
            $"{Environment.ProcessId}-{Guid.NewGuid():N}");
        var output = Path.Combine(root, "out");
        var exe = Path.Combine(output, "docker.exe");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteShimDirectory(root);

        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "docker-shim.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <AssemblyName>docker</AssemblyName>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(root, "Program.cs"), """
            var log = Environment.GetEnvironmentVariable("DOCKER_SHIM_LOG");
            if (string.IsNullOrEmpty(log))
            {
                return 1;
            }

            var lines = new List<string> { "---" };
            lines.AddRange(args);
            File.AppendAllLines(log, lines);
            if (args.Length > 0 && args[0] == "info")
            {
                Console.WriteLine("29.0.0");
            }

            return 0;
            """);

        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        process.StartInfo.ArgumentList.Add("publish");
        process.StartInfo.ArgumentList.Add("-c");
        process.StartInfo.ArgumentList.Add("Release");
        process.StartInfo.ArgumentList.Add("-o");
        process.StartInfo.ArgumentList.Add(output);
        process.StartInfo.ArgumentList.Add("--nologo");
        if (!process.Start())
        {
            throw new InvalidOperationException("could not start dotnet to publish the docker test shim");
        }

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(120000))
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException("docker test shim publish timed out");
        }

        process.WaitForExit();
        if (process.ExitCode != 0 || !File.Exists(exe))
        {
            throw new InvalidOperationException(
                "docker test shim publish failed\n" + stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
        }

        return output;
    }

    private static void DeleteShimDirectory(string root)
    {
        try
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string? FindPwsh() => FindOnPath(OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh");

    private static string? FindBash()
    {
        var fileName = OperatingSystem.IsWindows() ? "bash.exe" : "bash";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<string>();
        var path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(path))
        {
            foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), fileName);
                    if (File.Exists(candidate) && seen.Add(candidate) && !IsStubBash(candidate))
                    {
                        candidates.Add(candidate);
                    }
                }
                catch (Exception)
                {
                    // A broken PATH entry is not a shell.
                }
            }
        }

        if (OperatingSystem.IsWindows())
        {
            string[] installDirectories =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
            };
            foreach (var directory in installDirectories)
            {
                var gitBash = Path.Combine(directory, "Git", "bin", "bash.exe");
                if (File.Exists(gitBash) && seen.Add(gitBash))
                {
                    candidates.Add(gitBash);
                }
            }
        }

        foreach (var candidate in candidates)
        {
            if (ProbeBash(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool IsStubBash(string candidate)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return candidate.Contains("System32", StringComparison.OrdinalIgnoreCase) ||
               candidate.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ProbeBash(string candidate)
    {
        try
        {
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = candidate,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            process.StartInfo.ArgumentList.Add("-c");
            process.StartInfo.ArgumentList.Add("echo ok-bash");
            if (!process.Start() || !process.WaitForExit(5000) || process.ExitCode != 0)
            {
                return false;
            }

            return process.StandardOutput.ReadToEnd().Contains("ok-bash", StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (Exception)
            {
                // A broken PATH entry is not a shell.
            }
        }

        return null;
    }
}

public sealed class RequiresPwshFactAttribute : FactAttribute
{
    public RequiresPwshFactAttribute()
    {
        if (CleanupShells.Pwsh is null)
        {
            Skip = "pwsh is not installed";
        }
    }
}

public sealed class RequiresBashFactAttribute : FactAttribute
{
    public RequiresBashFactAttribute()
    {
        if (CleanupShells.Bash is null)
        {
            Skip = "bash is not installed";
        }
    }
}

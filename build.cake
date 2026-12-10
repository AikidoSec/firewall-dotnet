#load "nuget:https://www.nuget.org/api/v2?package=Cake.NuGet&version=6.1.0"

var target = Argument("target", "Default");
var configuration = Argument("configuration", "Release");
var framework = Argument("framework", "");
var sdkVersion = "";
if (!string.IsNullOrEmpty(framework))
{
    var parts = framework.Split('.');
    if (parts.Length >= 2)
    {
        sdkVersion = $"{parts[0]}.{parts[1]}";
    }
}
var solution = "./Aikido.Zen.sln";
var projectName = "Aikido.Zen.Core";
var zenInternalsVersion = "0.1.76";
var libVersion = Argument("libVersion", "1.2.5");

var baseUrl = $"https://github.com/AikidoSec/zen-internals/releases/download/v{zenInternalsVersion}/";
var librariesDir = $"./{projectName}/libraries";
var downloadRetries = Argument("downloadRetries", 10);
var downloadRetryDelaySeconds = Argument("downloadRetryDelaySeconds", 2);

var nativeLibraries = new[] {
    (Rid: "linux-x64", Asset: "libzen_internals_x86_64-unknown-linux-gnu.so", Library: "libzen_internals.so"),
    (Rid: "linux-arm64", Asset: "libzen_internals_aarch64-unknown-linux-gnu.so", Library: "libzen_internals.so"),
    (Rid: "linux-musl-x64", Asset: "libzen_internals_x86_64-unknown-linux-musl.so", Library: "libzen_internals.so"),
    (Rid: "linux-musl-arm64", Asset: "libzen_internals_aarch64-unknown-linux-musl.so", Library: "libzen_internals.so"),
    (Rid: "osx-x64", Asset: "libzen_internals_x86_64-apple-darwin.dylib", Library: "libzen_internals.dylib"),
    (Rid: "osx-arm64", Asset: "libzen_internals_aarch64-apple-darwin.dylib", Library: "libzen_internals.dylib"),
    (Rid: "win-x64", Asset: "libzen_internals_x86_64-pc-windows-gnu.dll", Library: "zen_internals.dll"),
    (Rid: "win-arm64", Asset: "libzen_internals_aarch64-pc-windows-msvc.dll", Library: "zen_internals.dll"),
};

Task("Clean")
    .Does(() =>
    {
        CleanDirectories("./**/bin");
        CleanDirectories("./**/obj");
        CleanDirectory(librariesDir);
        Information("Clean task completed successfully.");
    });

Task("DownloadLibraries")
    .Does(() =>
    {
        EnsureDirectoryExists(librariesDir);
        var downloadPath = $"{librariesDir}/{Guid.NewGuid():N}.tmp";
        try
        {
            foreach (var (rid, asset, library) in nativeLibraries)
            {
                var nativeDir = $"{librariesDir}/runtimes/{rid}/native";
                EnsureDirectoryExists(nativeDir);
                var libraryPath = $"{nativeDir}/{library}";
                Download($"{asset}.sha256sum", downloadPath);
                var expectedHash = System.IO.File.ReadAllText(downloadPath).Trim().Split(' ')[0];

                if (!FileExists(libraryPath) || !MatchesSha256(libraryPath, expectedHash))
                {
                    Download(asset, downloadPath);
                    if (!MatchesSha256(downloadPath, expectedHash))
                    {
                        throw new Exception($"SHA-256 mismatch for {asset} from Zen Internals {zenInternalsVersion}.");
                    }
                    System.IO.File.Move(downloadPath, libraryPath, overwrite: true);
                }

                System.IO.File.WriteAllText(downloadPath, $"{expectedHash}  {library}\n");
                System.IO.File.Move(downloadPath, $"{libraryPath}.sha256sum", overwrite: true);
            }
        }
        finally
        {
            System.IO.File.Delete(downloadPath);
        }
    });

bool MatchesSha256(string path, string expectedHash) =>
    string.Equals(CalculateFileHash(path, HashAlgorithm.SHA256).ToHex(), expectedHash, StringComparison.OrdinalIgnoreCase);

void Download(string file, string destination)
{
    var url = $"{baseUrl}{file}";
    Exception lastException = null;

    for (var attempt = 1; attempt <= downloadRetries; attempt++)
    {
        try
        {
            Information($"Downloading {url}. Attempt {attempt}/{downloadRetries}.");
            DownloadFile(url, destination);
            lastException = null;
            break;
        }
        catch (Exception ex)
        {
            lastException = ex;
            if (attempt == downloadRetries)
            {
                break;
            }

            Warning($"Download failed for {url}. Error: {ex.Message}. Retrying in {downloadRetryDelaySeconds}s.");
            System.Threading.Thread.Sleep(TimeSpan.FromSeconds(downloadRetryDelaySeconds * attempt));
        }
    }

    if (lastException != null)
    {
        throw new Exception($"Failed to download {url} after {downloadRetries} attempts.", lastException);
    }
}

Task("Restore")
    .Does(() =>
    {
        NuGetRestore(solution);
    });

Task("Build")
    .IsDependentOn("Clean")
    .IsDependentOn("DownloadLibraries")
    .IsDependentOn("Restore")
    .Does(() =>
    {
        try
        {
            // if the version is a prerelease, we need to remove the suffix to avoid assemblyinfo errors
            var version = libVersion.Split('-')[0];
            var msBuildSettings = new MSBuildSettings
            {
                Configuration = configuration,
                ToolVersion = MSBuildToolVersion.VS2026,
                Verbosity = Verbosity.Quiet,
                PlatformTarget = PlatformTarget.MSIL,
                MaxCpuCount = 1,
                DetailedSummary = false,
                NodeReuse = true
            }
            .WithTarget("Build")
            .WithProperty("version", version);

            var projects = GetFiles("./**/*.csproj")
                .Where(p => !p.FullPath.Contains("sample-apps") && !p.FullPath.Contains("Aikido.Zen.Benchmarks"));

            foreach (var project in projects)
            {
                MSBuild(project, msBuildSettings);
            }
            Information("Build task completed successfully.");
        }
        catch (Exception ex)
        {
            Error($"Build failed with error: {ex.Message}");
            throw;
        }
    });

Task("Rebuild")
    .IsDependentOn("Clean")
    .IsDependentOn("Build");

Task("Test")
    .IsDependentOn("Build")
    .Does(() =>
    {
        var coverageDir = MakeAbsolute(Directory("./coverage"));
        CleanDirectory(coverageDir);

        // Get test projects from Aikido.Zen.Test directory
        var testProjects = GetFiles("./**/Aikido.Zen.Test*.csproj") as IEnumerable<FilePath>;
        foreach (var project in testProjects)
        {
            // skip the e2e tests
            if (project.FullPath.Contains("End2End"))
            {
                Information($"Skipping test project {project.FullPath} for end-to-end tests");
                continue;
            }

            // skip tests for the wrong framework
            Information($"Running tests for {project.FullPath} on .NET Framework {framework}");
            if (framework.StartsWith("4.") && project.FullPath.Contains("DotNetCore"))
            {
                Information($"Skipping test project {project.FullPath} for .NET Framework {framework}");
                continue;
            }
            if (!framework.StartsWith("4.") && project.FullPath.Contains("DotNetFramework"))
            {
                Information($"Skipping test project {project.FullPath} for .NET Framework {framework}");
                continue;
            }

            var logFilePath = $"{coverageDir.FullPath}/test-results-{project.GetFilenameWithoutExtension()}.trx";
            var outputLogPath = $"{coverageDir.FullPath}/test-output-{project.GetFilenameWithoutExtension()}.log";
            var errorLogPath = $"{coverageDir.FullPath}/test-error-{project.GetFilenameWithoutExtension()}.log";

            // Create or clear the log files
            System.IO.File.WriteAllText(outputLogPath, "");
            System.IO.File.WriteAllText(errorLogPath, "");

            var stdOutput = new List<string>();
            var stdError = new List<string>();

            var testArguments = new ProcessArgumentBuilder()
                .Append("test")
                .AppendQuoted(project.FullPath)
                .Append("--configuration")
                .Append(configuration)
                .Append("--no-build")
                .Append("--no-restore")
                .Append("--verbosity")
                .Append("detailed")
                .Append("--logger")
                .AppendQuoted($"trx;LogFileName={logFilePath}");

            if (project.FullPath.EndsWith("Aikido.Zen.Tests.csproj") ||
                project.FullPath.EndsWith("Aikido.Zen.Tests.DotNetCore.csproj"))
            {
                testArguments.Append("--framework").Append(sdkVersion == "11.0" ? "net11.0" : "net10.0");
            }

            // Only collect coverage for the main tests project.
            if (project.FullPath.EndsWith("Aikido.Zen.Tests.csproj"))
            {
                testArguments = testArguments
                    .Append("--collect")
                    .AppendQuoted("XPlat Code Coverage;Format=lcov;Include=[Aikido.Zen.*]*;Exclude=[Aikido.Zen.Test]*")
                    .Append("--results-directory")
                    .AppendQuoted(coverageDir.FullPath);
            }

            try
            {
                var process = StartAndReturnProcess(
                    "dotnet",
                    new ProcessSettings
                    {
                        Arguments = testArguments,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        Silent = true
                    }
                );

                process.GetStandardOutput().ToList().ForEach(line =>
                {
                    stdOutput.Add(line);
                    System.IO.File.AppendAllText(outputLogPath, line + Environment.NewLine);
                });

                process.GetStandardError().ToList().ForEach(line =>
                {
                    stdError.Add(line);
                    System.IO.File.AppendAllText(errorLogPath, line + Environment.NewLine);
                });

                process.WaitForExit();

                if (process.GetExitCode() != 0)
                {
                    throw new Exception($"Test failed for {project.GetFilename()}. Exit code: {process.GetExitCode()}");
                }
            }
            catch (Exception ex)
            {
                Error($"Test failed for {project.GetFilename()}: {ex.Message}");

                // Print the captured output
                Information("=== Test Standard Output ===");
                foreach (var line in stdOutput)
                {
                    Information(line);
                }

                Information("=== Test Standard Error ===");
                foreach (var line in stdError)
                {
                    Error(line);
                }

                Information($"Full test output log: {outputLogPath}");
                Information($"Full test error log: {errorLogPath}");

                throw;
            }
        }
        var coverageReport = GetFiles($"{coverageDir.FullPath}/*/coverage.info").Single();
        CopyFile(coverageReport, $"{coverageDir.FullPath}/lcov.info");
        Information($"Test task completed successfully. Coverage report at: {coverageDir.FullPath}");
    });

/// <summary>
/// Task to run end-to-end tests.
/// </summary>
Task("TestE2E")
    .IsDependentOn("Build")
    .Does(() =>
    {
        // Get test projects from Aikido.Zen.Test.End2End directory
        var testProjects = GetFiles("./Aikido.Zen.Test.End2End/*.csproj");
        foreach (var project in testProjects)
        {
            DotNetTest(project.FullPath, new DotNetTestSettings
            {
                DiagnosticOutput = true,
                Configuration = configuration,
                NoBuild = true,
                NoRestore = true,
                ArgumentCustomization = args => args
                    .Append("--verbosity detailed")
                    .Append("--logger console;verbosity=detailed")
            });
        }
        Information($"TestE2E task completed successfully.");
    });

Task("Pack")
    .Does(() =>
    {
        if (configuration == "Release")
        {
            var projects = new[] {
                "./Aikido.Zen.DotNetFramework/Aikido.Zen.DotNetFramework.csproj",
                "./Aikido.Zen.DotNetCore/Aikido.Zen.DotNetCore.csproj"
            };

            foreach (var project in projects)
            {
                var specFile = project.Replace(".csproj", ".nuspec");
                var nugetPackSettings = new NuGetPackSettings
                {
                    OutputDirectory = "./artifacts",
                    Version = libVersion,
                    Symbols = true,
                    SymbolPackageFormat = "snupkg"
                };
                NuGetPack(specFile, nugetPackSettings);
            }
            Information("Pack task completed successfully.");
        }
        else
        {
            Information("Skipping NuGet package creation as configuration is not Release.");
        }
    });

Task("CreatePackages")
    .IsDependentOn("Build")
    .IsDependentOn("Pack");

Task("Default")
    .IsDependentOn("Build");

RunTarget(target);

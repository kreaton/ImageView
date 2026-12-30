using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using Velopack;
using Velopack.Locators;
using Velopack.Logging;
using Velopack.Sources;

namespace KreatonView.Tests;

/// <summary>
/// Stands in for GitHub and for Velopack's installer: it offers one release, made on the spot, and writes down
/// how the installer would have been started. Everything in between is the real Velopack.
/// </summary>
public sealed class TestReleases : IUpdateSource, IProcessImpl
{
    private readonly byte[] _package;
    private readonly VelopackAsset _asset;

    /// <param name="folder">An empty folder to act as the installation.</param>
    /// <param name="installed">The version that is installed, or null when the app runs from a build folder.</param>
    /// <param name="offered">The version that can be downloaded.</param>
    public TestReleases(string folder, string? installed, string offered)
    {
        _package = CreatePackage(offered);
        _asset = new VelopackAsset
        {
            PackageId = "KreatonView", Version = SemanticVersion.Parse(offered), Type = VelopackAssetType.Full,
            FileName = $"KreatonView-{offered}-full.nupkg", Size = _package.Length,
            SHA1 = Convert.ToHexString(SHA1.HashData(_package)), SHA256 = Convert.ToHexString(SHA256.HashData(_package))
        };
        var packages = Directory.CreateDirectory(Path.Combine(folder, "packages")).FullName;
        var updateExe = Path.Combine(folder, "Update.exe");
        File.WriteAllText(updateExe, "not a program");
        Manager = new UpdateManager(this, null, new Locator(this, installed, packages, folder, updateExe));
    }

    public UpdateManager Manager { get; }

    public int Checks;
    public int Downloads;

    /// <summary>Acts as if GitHub can't be reached.</summary>
    public bool Offline { get; set; }

    /// <summary>Delivers a package that is not what the release says it is.</summary>
    public bool Damaged { get; set; }

    /// <summary>Holds the download back until it is set.</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>The command line of every installer that was started.</summary>
    public List<string[]> Installers { get; } = [];

    private static byte[] CreatePackage(string version)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            Add("KreatonView.nuspec", $"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd">
                  <metadata>
                    <id>KreatonView</id><version>{version}</version><title>KreatonView</title><authors>Test</authors>
                    <description>Test</description><channel>win</channel><mainExe>KreatonView.exe</mainExe><os>win</os><rid>win-x64</rid>
                  </metadata>
                </package>
                """);
            Add("lib/app/KreatonView.exe", "not a program either");
            Add("Squirrel.exe", "a newer Update.exe");

            void Add(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        return stream.ToArray();
    }

    Task<VelopackAssetFeed> IUpdateSource.GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId, VelopackAsset? latestLocalRelease)
    {
        Interlocked.Increment(ref Checks);
        return Offline
            ? Task.FromException<VelopackAssetFeed>(new IOException("GitHub is away."))
            : Task.FromResult(new VelopackAssetFeed { Assets = [_asset] });
    }

    async Task IUpdateSource.DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken)
    {
        Interlocked.Increment(ref Downloads);
        if (Hold != null) await Hold.Task;
        await File.WriteAllBytesAsync(localFile, Damaged ? [.. _package.Reverse()] : _package, cancelToken);
    }

    string IProcessImpl.GetCurrentProcessPath() => Environment.ProcessPath!;
    uint IProcessImpl.GetCurrentProcessId() => (uint)Environment.ProcessId;
    void IProcessImpl.StartProcess(string exePath, IEnumerable<string> args, string? workDir, bool showWindow) => Installers.Add([.. args]);
    void IProcessImpl.Exit(int exitCode) => throw new InvalidOperationException("The app must close by itself.");

    private sealed class Locator(TestReleases owner, string? installed, string packages, string folder, string updateExe)
        : TestVelopackLocator("KreatonView", installed ?? "0.0.0", packages, folder, folder, updateExe, "win")
    {
        public override SemanticVersion? CurrentlyInstalledVersion => installed == null ? null : SemanticVersion.Parse(installed);
        public override IProcessImpl Process => owner;
    }
}

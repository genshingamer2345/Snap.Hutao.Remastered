// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Snap.Hutao.Remastered.Service.Game.ContentDelivery;

public sealed record OfflineContentDeliveryImportResult(
    bool Imported,
    string? SourceDirectory,
    ImmutableArray<string> ImportedFiles,
    bool HasFullTrust,
    bool HasTargetIsland,
    ImmutableArray<string> AvailableIslandVersions);

/// <summary>Resolves and optionally merges local content-delivery snapshots. It never contacts a server.</summary>
public static class OfflineContentDelivery
{
    public const string DirectoryName = "OfflineContentDelivery";
    public const string FullTrustFileName = "Snap.Hutao.Remastered.FullTrust.exe";
    public const string ManifestFileName = "SHA256SUMS.txt";
    private const string IslandPrefix = "Snap.Hutao.Remastered.UnlockerIsland_";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string DirectoryPath => Path.Combine(AppContext.BaseDirectory, DirectoryName);

    // Evaluate dynamically so snapshots merged at runtime take effect immediately without restart.
    public static bool IsEnabled => IsRequested(AppContext.BaseDirectory, Environment.GetEnvironmentVariable("SNAP_HUTAO_OFFLINE_CONTENT_DELIVERY"));

    public static bool IsRequested(string applicationDirectory, string? optIn)
        => string.Equals(optIn, "1", StringComparison.Ordinal) || Directory.Exists(Path.Combine(applicationDirectory, DirectoryName));

    public static string IslandFileName(Version gameVersion) => $"{IslandPrefix}{gameVersion}.dll";

    public static string RequireFile(string fileName) => RequireFile(DirectoryPath, fileName);

    public static bool TryValidateFile(string directory, string fileName, out string? path)
    {
        try
        {
            path = RequireFile(directory, fileName);
            return true;
        }
        catch
        {
            path = null;
            return false;
        }
    }

    public static string RequireFile(string directory, string fileName)
    {
        if (!IsAllowedFileName(fileName))
        {
            throw new ArgumentException("Unsupported offline content file name.", nameof(fileName));
        }

        string manifestPath = Path.Combine(directory, ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            throw new InvalidOperationException($"离线资源清单缺失：{manifestPath}。请使用经过核验的资源快照，不会自动联网下载。");
        }

        string? expected = null;
        foreach (string line in File.ReadLines(manifestPath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.Length < 67 || line[64] != ' ' || line[65] != ' ')
                throw new InvalidDataException("离线资源 SHA-256 清单格式错误。");
            try { _ = Convert.FromHexString(line.AsSpan(0, 64)); }
            catch (FormatException ex) { throw new InvalidDataException("离线资源 SHA-256 清单格式错误。", ex); }
            string name = line[66..];
            if (!IsAllowedFileName(name)) throw new InvalidDataException("离线资源清单含有不支持的文件名。");
            if (!string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) continue;
            if (expected is not null) throw new InvalidDataException($"离线资源清单重复：{fileName}");
            expected = line[..64];
        }

        string path = Path.Combine(directory, fileName);
        if (expected is null || !File.Exists(path))
            throw new FileNotFoundException($"离线快照不包含当前版本所需资源：{fileName}。不会使用其他游戏版本的 DLL 或自动下载。", path);

        using FileStream stream = File.OpenRead(path);
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(stream)), expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"离线资源校验失败：{fileName}");

        return path;
    }

    public static bool IsValidX64Pe(string path, bool expectDll)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }

            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = stream.Length;
            if (length < 64)
            {
                return false;
            }

            Span<byte> dosHeader = stackalloc byte[64];
            if (!TryReadExactly(stream, dosHeader) || dosHeader[0] != (byte)'M' || dosHeader[1] != (byte)'Z')
            {
                return false;
            }

            int peOffset = BinaryPrimitives.ReadInt32LittleEndian(dosHeader[60..64]);
            if (peOffset < 64 || peOffset > length - 24)
            {
                return false;
            }

            stream.Position = peOffset;
            Span<byte> peHeader = stackalloc byte[24];
            if (!TryReadExactly(stream, peHeader))
            {
                return false;
            }

            if (peHeader[0] != (byte)'P' || peHeader[1] != (byte)'E' || peHeader[2] != 0 || peHeader[3] != 0)
            {
                return false;
            }

            ushort machine = BinaryPrimitives.ReadUInt16LittleEndian(peHeader[4..6]);
            ushort characteristics = BinaryPrimitives.ReadUInt16LittleEndian(peHeader[22..24]);
            return machine == 0x8664 && ((characteristics & 0x2000) != 0) == expectDll;
        }
        catch
        {
            return false;
        }
    }

    public static ImmutableArray<string> ListAvailableIslandVersions(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return [];
        }

        List<string> versions = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string filePath in Directory.EnumerateFiles(directory, $"{IslandPrefix}*.dll", SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(filePath);
                if (!IsAllowedFileName(fileName) || string.Equals(fileName, FullTrustFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string version = fileName[IslandPrefix.Length..^4];
                if (seen.Add(version))
                {
                    versions.Add(version);
                }
            }
        }
        catch
        {
            // Ignore unreadable directories.
        }

        versions.Sort(StringComparer.Ordinal);
        return [.. versions];
    }

    public static ImmutableArray<string> EnumerateDefaultCandidateDirectories(
        string? currentDataDirectory,
        string? extraDataDirectory,
        string? applicationBaseDirectory = null)
    {
        List<string> candidates = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        void AddIfExists(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
                if (seen.Add(full) && Directory.Exists(full))
                {
                    candidates.Add(full);
                }
            }
            catch
            {
                // Ignore invalid or inaccessible paths.
            }
        }

        if (!string.IsNullOrWhiteSpace(currentDataDirectory))
        {
            AddIfExists(Path.Combine(currentDataDirectory, "Repository", "Snap.ContentDelivery"));
        }

        if (!string.IsNullOrWhiteSpace(extraDataDirectory))
        {
            AddIfExists(Path.Combine(extraDataDirectory, "Repository", "Snap.ContentDelivery"));
        }

        try
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                string docs = Path.Combine(userProfile, "Documents");
                AddIfExists(Path.Combine(docs, "Hutao", "Repository", "Snap.ContentDelivery"));
                AddIfExists(Path.Combine(docs, "HutaoAlpha", "Repository", "Snap.ContentDelivery"));
                AddIfExists(Path.Combine(docs, "HutaoCanary", "Repository", "Snap.ContentDelivery"));
            }
        }
        catch
        {
        }

        try
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                AddIfExists(Path.Combine(localAppData, "SnapHutaoRemastered", "Repository", "Snap.ContentDelivery"));
                AddIfExists(Path.Combine(localAppData, "Hutao", "Repository", "Snap.ContentDelivery"));

                string packagesDir = Path.Combine(localAppData, "Packages");
                if (Directory.Exists(packagesDir))
                {
                    foreach (string pkg in Directory.EnumerateDirectories(packagesDir, "*Hutao*", SearchOption.TopDirectoryOnly))
                    {
                        AddIfExists(Path.Combine(pkg, "LocalState", "Hutao", "Repository", "Snap.ContentDelivery"));
                        AddIfExists(Path.Combine(pkg, "LocalState", "HutaoAlpha", "Repository", "Snap.ContentDelivery"));
                        AddIfExists(Path.Combine(pkg, "LocalState", "HutaoCanary", "Repository", "Snap.ContentDelivery"));
                        AddIfExists(Path.Combine(pkg, "LocalState", "Repository", "Snap.ContentDelivery"));
                        AddIfExists(Path.Combine(pkg, "LocalCache", "Local", "Hutao", "Repository", "Snap.ContentDelivery"));
                    }
                }
            }
        }
        catch
        {
        }

        try
        {
            string baseDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
                string.IsNullOrWhiteSpace(applicationBaseDirectory) ? AppContext.BaseDirectory : applicationBaseDirectory));
            DirectoryInfo? portableRoot = Directory.GetParent(baseDir);
            DirectoryInfo? parentContainer = portableRoot?.Parent;
            if (parentContainer is not null && parentContainer.Exists)
            {
                foreach (string sibling in Directory.EnumerateDirectories(parentContainer.FullName, "*Hutao*", SearchOption.TopDirectoryOnly))
                {
                    AddIfExists(Path.Combine(sibling, "App", DirectoryName));
                    AddIfExists(Path.Combine(sibling, "Snap.Hutao.Data", "Repository", "Snap.ContentDelivery"));
                    AddIfExists(Path.Combine(sibling, "Repository", "Snap.ContentDelivery"));
                }
            }
        }
        catch
        {
        }

        return [.. candidates];
    }

    public static OfflineContentDeliveryImportResult TryAutoImportFromLocalInstallations(
        string? currentDataDirectory,
        string? extraDataDirectory,
        string? targetIslandFileName = null)
    {
        ImmutableArray<string> candidates = EnumerateDefaultCandidateDirectories(
            currentDataDirectory,
            extraDataDirectory,
            AppContext.BaseDirectory);
        return TryMergeFromCandidates(DirectoryPath, candidates, targetIslandFileName);
    }

    public static OfflineContentDeliveryImportResult TryMergeFromCandidates(
        string destinationDirectory,
        IEnumerable<string> candidateDirectories,
        string? targetIslandFileName = null)
    {
        string destFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationDirectory));
        bool destExists = Directory.Exists(destFull);

        HashSet<string> existingValidFiles = new(StringComparer.OrdinalIgnoreCase);
        if (destExists)
        {
            foreach (string fileName in ListValidAllowedFiles(destFull))
            {
                existingValidFiles.Add(fileName);
            }
        }

        List<(string Path, int Score, List<string> Files)> scoredCandidates = [];
        HashSet<string> seenCandidates = new(StringComparer.OrdinalIgnoreCase);
        foreach (string rawCandidate in candidateDirectories)
        {
            if (string.IsNullOrWhiteSpace(rawCandidate))
            {
                continue;
            }

            string candidate;
            try
            {
                candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rawCandidate));
            }
            catch
            {
                continue;
            }

            if (string.Equals(candidate, destFull, StringComparison.OrdinalIgnoreCase)
                || !seenCandidates.Add(candidate)
                || !Directory.Exists(candidate))
            {
                continue;
            }

            List<string> validFiles = ListValidAllowedFiles(candidate);
            if (validFiles.Count == 0)
            {
                continue;
            }

            bool hasFt = ContainsIgnoreCase(validFiles, FullTrustFileName);
            bool hasTarget = !string.IsNullOrEmpty(targetIslandFileName) && ContainsIgnoreCase(validFiles, targetIslandFileName);
            int score = (hasFt && hasTarget) ? 3 : hasTarget ? 2 : hasFt ? 1 : 0;
            scoredCandidates.Add((candidate, score, validFiles));
        }

        scoredCandidates.Sort(static (a, b) => b.Score.CompareTo(a.Score));

        List<string> importedFiles = [];
        string? firstSource = null;

        foreach ((string candidate, _, List<string> validFiles) in scoredCandidates)
        {
            foreach (string fileName in validFiles)
            {
                if (existingValidFiles.Contains(fileName))
                {
                    continue;
                }

                string srcPath = Path.Combine(candidate, fileName);
                string dstPath = Path.Combine(destFull, fileName);
                string tmpPath = dstPath + ".tmp";
                try
                {
                    if (!destExists)
                    {
                        Directory.CreateDirectory(destFull);
                        destExists = true;
                    }

                    string srcHash = ComputeSha256HexLower(srcPath);
                    File.Copy(srcPath, tmpPath, overwrite: true);
                    string tmpHash = ComputeSha256HexLower(tmpPath);
                    if (!string.Equals(srcHash, tmpHash, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(tmpPath);
                        continue;
                    }

                    File.Move(tmpPath, dstPath, overwrite: true);
                    existingValidFiles.Add(fileName);
                    importedFiles.Add(fileName);
                    firstSource ??= candidate;
                }
                catch
                {
                    TryDeleteQuietly(tmpPath);
                }
            }
        }

        string manifestPath = Path.Combine(destFull, ManifestFileName);
        if (destExists && existingValidFiles.Count > 0 && (importedFiles.Count > 0 || !File.Exists(manifestPath)))
        {
            WriteManifestAtomic(destFull, manifestPath);
        }

        bool hasFullTrust = existingValidFiles.Contains(FullTrustFileName);
        bool hasTargetIsland = !string.IsNullOrEmpty(targetIslandFileName) && existingValidFiles.Contains(targetIslandFileName);
        ImmutableArray<string> availableVersions = destExists ? ListAvailableIslandVersions(destFull) : [];

        return new(
            Imported: importedFiles.Count > 0,
            SourceDirectory: firstSource,
            ImportedFiles: [.. importedFiles],
            HasFullTrust: hasFullTrust,
            HasTargetIsland: hasTargetIsland,
            AvailableIslandVersions: availableVersions);
    }

    private static List<string> ListValidAllowedFiles(string directory)
    {
        List<string> results = [];
        try
        {
            foreach (string filePath in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(filePath);
                if (!IsAllowedFileName(fileName))
                {
                    continue;
                }

                bool expectDll = fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                if (IsValidX64Pe(filePath, expectDll))
                {
                    results.Add(fileName);
                }
            }
        }
        catch
        {
            // Ignore unreadable directories.
        }

        results.Sort(StringComparer.OrdinalIgnoreCase);
        return results;
    }

    private static void WriteManifestAtomic(string directory, string manifestPath)
    {
        List<string> validFiles = ListValidAllowedFiles(directory);
        if (validFiles.Count == 0)
        {
            return;
        }

        StringBuilder sb = new();
        foreach (string fileName in validFiles)
        {
            string filePath = Path.Combine(directory, fileName);
            string hash = ComputeSha256HexLower(filePath);
            sb.Append(hash).Append("  ").Append(fileName).Append('\n');
        }

        string tmpPath = manifestPath + ".tmp";
        try
        {
            File.WriteAllText(tmpPath, sb.ToString(), Utf8NoBom);
            File.Move(tmpPath, manifestPath, overwrite: true);
        }
        catch
        {
            TryDeleteQuietly(tmpPath);
            throw;
        }
    }

    private static string ComputeSha256HexLower(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static bool TryReadExactly(Stream stream, Span<byte> buffer)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = stream.Read(buffer[totalRead..]);
            if (read <= 0)
            {
                return false;
            }

            totalRead += read;
        }

        return true;
    }

    private static bool ContainsIgnoreCase(List<string> list, string target)
    {
        foreach (string item in list)
        {
            if (string.Equals(item, target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static bool IsAllowedFileName(string fileName)
    {
        if (string.Equals(fileName, FullTrustFileName, StringComparison.OrdinalIgnoreCase)) return true;
        if (!fileName.StartsWith(IslandPrefix, StringComparison.OrdinalIgnoreCase) || !fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return false;
        ReadOnlySpan<char> versionText = fileName.AsSpan(IslandPrefix.Length, fileName.Length - IslandPrefix.Length - 4);
        return Version.TryParse(versionText, out Version? version) && versionText.SequenceEqual(version.ToString().AsSpan());
    }
}

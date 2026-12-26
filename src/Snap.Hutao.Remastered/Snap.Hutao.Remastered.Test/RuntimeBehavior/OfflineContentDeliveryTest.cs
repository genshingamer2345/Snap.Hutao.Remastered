// Licensed under the MIT license.

using Snap.Hutao.Remastered.Service.Game.ContentDelivery;
using System;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;

namespace Snap.Hutao.Remastered.Test.RuntimeBehavior;

[TestClass]
public sealed class OfflineContentDeliveryTest
{
    [TestMethod]
    public void OfflineRequestDoesNotDependOnInternetOrExistingFiles()
    {
        string root = UniqueDirectory();
        try
        {
            Assert.IsFalse(OfflineContentDelivery.IsRequested(root, null));
            Assert.IsTrue(OfflineContentDelivery.IsRequested(root, "1"));
            Directory.CreateDirectory(Path.Combine(root, OfflineContentDelivery.DirectoryName));
            Assert.IsTrue(OfflineContentDelivery.IsRequested(root, null));
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public void ValidSnapshotSelectsOnlyExactGameVersionAndHelper()
    {
        string root = UniqueDirectory();
        try
        {
            string versionFile = OfflineContentDelivery.IslandFileName(new Version(6, 3, 0));
            string helper = OfflineContentDelivery.FullTrustFileName;
            string manifest = CreateFixture(root, versionFile) + CreateFixture(root, helper);
            File.WriteAllText(Path.Combine(root, OfflineContentDelivery.ManifestFileName), manifest);
            Assert.AreEqual(Path.Combine(root, versionFile), OfflineContentDelivery.RequireFile(root, versionFile));
            Assert.AreEqual(Path.Combine(root, helper), OfflineContentDelivery.RequireFile(root, helper));
            Assert.ThrowsExactly<FileNotFoundException>(() => OfflineContentDelivery.RequireFile(root, OfflineContentDelivery.IslandFileName(new Version(6, 4, 0))));
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public void MissingTamperedOrDuplicateSnapshotFailsClosed()
    {
        string root = UniqueDirectory();
        try
        {
            string name = OfflineContentDelivery.FullTrustFileName;
            string path = Path.Combine(root, OfflineContentDelivery.ManifestFileName);
            Assert.ThrowsExactly<InvalidOperationException>(() => OfflineContentDelivery.RequireFile(root, name));
            string line = CreateFixture(root, name);
            File.WriteAllText(path, line + line);
            Assert.ThrowsExactly<InvalidDataException>(() => OfflineContentDelivery.RequireFile(root, name));
            File.WriteAllText(path, line);
            File.WriteAllText(Path.Combine(root, name), "altered fixture");
            Assert.ThrowsExactly<InvalidDataException>(() => OfflineContentDelivery.RequireFile(root, name));
            Assert.ThrowsExactly<ArgumentException>(() => OfflineContentDelivery.RequireFile(root, "../untrusted.dll"));
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public void IsValidX64PeChecksArchitectureAndImageKind()
    {
        string root = UniqueDirectory();
        try
        {
            string exe = Path.Combine(root, "helper.exe");
            string dll = Path.Combine(root, "island.dll");
            string x86 = Path.Combine(root, "x86.dll");
            string corrupt = Path.Combine(root, "corrupt.dll");

            WriteSyntheticPe(exe, machine: 0x8664, isDll: false, tag: 1);
            WriteSyntheticPe(dll, machine: 0x8664, isDll: true, tag: 2);
            WriteSyntheticPe(x86, machine: 0x014C, isDll: true, tag: 3);
            File.WriteAllBytes(corrupt, [1, 2, 3, 4]);

            Assert.IsTrue(OfflineContentDelivery.IsValidX64Pe(exe, expectDll: false));
            Assert.IsFalse(OfflineContentDelivery.IsValidX64Pe(exe, expectDll: true));
            Assert.IsTrue(OfflineContentDelivery.IsValidX64Pe(dll, expectDll: true));
            Assert.IsFalse(OfflineContentDelivery.IsValidX64Pe(dll, expectDll: false));
            Assert.IsFalse(OfflineContentDelivery.IsValidX64Pe(x86, expectDll: true));
            Assert.IsFalse(OfflineContentDelivery.IsValidX64Pe(corrupt, expectDll: true));
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public void TryMergeFromCandidatesImportsAndWritesValidManifest()
    {
        string root = UniqueDirectory();
        try
        {
            string source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
            string dest = Path.Combine(root, "dest", OfflineContentDelivery.DirectoryName);
            string dllName = OfflineContentDelivery.IslandFileName(new Version(7, 3, 0));

            WriteSyntheticPe(Path.Combine(source, OfflineContentDelivery.FullTrustFileName), 0x8664, isDll: false, tag: 10);
            WriteSyntheticPe(Path.Combine(source, dllName), 0x8664, isDll: true, tag: 11);

            OfflineContentDeliveryImportResult result = OfflineContentDelivery.TryMergeFromCandidates(dest, [source], dllName);
            Assert.IsTrue(result.Imported);
            Assert.IsTrue(result.HasFullTrust);
            Assert.IsTrue(result.HasTargetIsland);
            Assert.AreEqual(source, result.SourceDirectory);
            Assert.AreEqual(2, result.ImportedFiles.Length);
            Assert.IsTrue(result.AvailableIslandVersions.Contains("7.3.0"));
            Assert.AreEqual(Path.Combine(dest, OfflineContentDelivery.FullTrustFileName), OfflineContentDelivery.RequireFile(dest, OfflineContentDelivery.FullTrustFileName));
            Assert.AreEqual(Path.Combine(dest, dllName), OfflineContentDelivery.RequireFile(dest, dllName));
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public void TryMergeFromCandidatesPrefersTargetVersionAndMergesIncrementally()
    {
        string root = UniqueDirectory();
        try
        {
            string oldOnly = Directory.CreateDirectory(Path.Combine(root, "oldOnly")).FullName;
            string complete = Directory.CreateDirectory(Path.Combine(root, "complete")).FullName;
            string dest = Directory.CreateDirectory(Path.Combine(root, "dest")).FullName;
            string oldDll = OfflineContentDelivery.IslandFileName(new Version(7, 2, 0));
            string targetDll = OfflineContentDelivery.IslandFileName(new Version(7, 3, 0));

            // Pre-existing valid FullTrust in destination must be preserved untouched.
            string destFt = Path.Combine(dest, OfflineContentDelivery.FullTrustFileName);
            WriteSyntheticPe(destFt, 0x8664, isDll: false, tag: 99);
            byte[] originalFt = File.ReadAllBytes(destFt);

            WriteSyntheticPe(Path.Combine(oldOnly, oldDll), 0x8664, isDll: true, tag: 20);
            WriteSyntheticPe(Path.Combine(complete, OfflineContentDelivery.FullTrustFileName), 0x8664, isDll: false, tag: 30);
            WriteSyntheticPe(Path.Combine(complete, targetDll), 0x8664, isDll: true, tag: 31);

            OfflineContentDeliveryImportResult result = OfflineContentDelivery.TryMergeFromCandidates(dest, [oldOnly, complete], targetDll);
            Assert.IsTrue(result.Imported);
            Assert.IsTrue(result.HasFullTrust);
            Assert.IsTrue(result.HasTargetIsland);
            Assert.AreEqual(complete, result.SourceDirectory);
            CollectionAssert.AreEqual(originalFt, File.ReadAllBytes(destFt));
            Assert.IsTrue(result.AvailableIslandVersions.Contains("7.2.0"));
            Assert.IsTrue(result.AvailableIslandVersions.Contains("7.3.0"));
            Assert.IsTrue(OfflineContentDelivery.TryValidateFile(dest, OfflineContentDelivery.FullTrustFileName, out _));
            Assert.IsTrue(OfflineContentDelivery.TryValidateFile(dest, targetDll, out _));
            Assert.IsTrue(OfflineContentDelivery.TryValidateFile(dest, oldDll, out _));
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public void TryMergeFromCandidatesDoesNotCreateEmptyDestinationWhenNothingFound()
    {
        string root = UniqueDirectory();
        try
        {
            string emptySource = Directory.CreateDirectory(Path.Combine(root, "empty")).FullName;
            File.WriteAllText(Path.Combine(emptySource, OfflineContentDelivery.FullTrustFileName), "not a pe");
            string dest = Path.Combine(root, "dest", OfflineContentDelivery.DirectoryName);

            OfflineContentDeliveryImportResult result = OfflineContentDelivery.TryMergeFromCandidates(dest, [emptySource], OfflineContentDelivery.IslandFileName(new Version(7, 3, 0)));
            Assert.IsFalse(result.Imported);
            Assert.IsFalse(result.HasFullTrust);
            Assert.IsFalse(result.HasTargetIsland);
            Assert.IsFalse(Directory.Exists(dest));
            Assert.IsFalse(OfflineContentDelivery.IsRequested(Path.Combine(root, "dest"), null));
        }
        finally { Directory.Delete(root, true); }
    }

    private static string UniqueDirectory() => Directory.CreateTempSubdirectory("hutao-offline-test-").FullName;

    private static string CreateFixture(string root, string name)
    {
        byte[] data = [1, 2, 3, 4]; // inert test data, never executed
        File.WriteAllBytes(Path.Combine(root, name), data);
        return $"{Convert.ToHexString(SHA256.HashData(data))}  {name}\n";
    }

    private static void WriteSyntheticPe(string path, ushort machine, bool isDll, byte tag)
    {
        byte[] data = new byte[128];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(60, 4), 64);
        data[64] = (byte)'P';
        data[65] = (byte)'E';
        data[66] = 0;
        data[67] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(68, 2), machine);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(86, 2), (ushort)(isDll ? 0x2022 : 0x0022));
        data[127] = tag;
        File.WriteAllBytes(path, data);
    }
}

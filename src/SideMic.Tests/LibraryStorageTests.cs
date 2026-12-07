using System.IO.Compression;
using SideMic.App.Models;
using SideMic.App.SystemIntegration;
using Xunit;

namespace SideMic.Tests;

/// <summary>Where the audio library lives, moving it, finding lost files, cleaning up and restoring backups.</summary>
public sealed class LibraryStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"SideMic_Lib_{Guid.NewGuid():N}");

    private string Dir(string name)
    {
        var d = Path.Combine(_root, name);
        Directory.CreateDirectory(d);
        return d;
    }

    private static string WriteFile(string path, int size = 8)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Enumerable.Range(0, size).Select(i => (byte)i).ToArray());
        return path;
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void MoveLibrary_CopiesClipsRepointsPathsAndIsRememberedOnNextStart()
    {
        var data = Dir("data");
        var target = Path.Combine(_root, "elsewhere", "MySounds");
        var store = new ConfigStore(data);

        var inside = WriteFile(Path.Combine(store.ClipsDirectory, "packs", "a.wav"));
        var outside = WriteFile(Path.Combine(_root, "originals", "b.wav"));
        var lib = store.LoadLibrary();
        lib.Clips.Add(new SoundClip { Name = "inside", FilePath = inside });
        lib.Clips.Add(new SoundClip { Name = "outside", FilePath = outside });
        store.SaveLibrary(lib);

        var moved = store.MoveLibrary(lib, target);

        Assert.Equal(Path.GetFullPath(target), store.LibraryDirectory);
        Assert.Equal(Path.Combine(target, "clips", "packs", "a.wav"), moved.Clips[0].FilePath);
        Assert.True(File.Exists(moved.Clips[0].FilePath));
        Assert.Equal(outside, moved.Clips[1].FilePath);
        Assert.False(File.Exists(inside));
        Assert.False(File.Exists(Path.Combine(data, "library.json")));
        // Settings stay with the program.
        Assert.True(File.Exists(Path.Combine(data, "settings.json")) || !File.Exists(Path.Combine(target, "settings.json")));

        var restarted = new ConfigStore(data);
        Assert.Equal(Path.GetFullPath(target), restarted.LibraryDirectory);
        Assert.Equal(2, restarted.LoadLibrary().Clips.Count);
    }

    [Fact]
    public void MoveLibrary_RefusesAFolderThatAlreadyHoldsALibrary()
    {
        var store = new ConfigStore(Dir("data"));
        var other = new ConfigStore(Dir("other"));
        other.SaveLibrary(other.LoadLibrary());

        var ex = Assert.Throws<InvalidOperationException>(() => store.MoveLibrary(store.LoadLibrary(), other.DataDirectory));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    [Fact]
    public void OpenLibrary_SwitchesToAnExistingLibraryAndBackToTheDefault()
    {
        var data = Dir("data");
        var store = new ConfigStore(data);
        var mine = store.LoadLibrary();
        mine.Clips.Add(new SoundClip { Name = "mine" });
        store.SaveLibrary(mine);

        var shared = new ConfigStore(Dir("shared"));
        var sharedLib = shared.LoadLibrary();
        sharedLib.Clips.Add(new SoundClip { Name = "shared" });
        shared.SaveLibrary(sharedLib);

        var opened = store.OpenLibrary(shared.DataDirectory);
        Assert.Equal("shared", Assert.Single(opened.Clips).Name);

        var back = store.OpenLibrary(store.DefaultLibraryDirectory);
        Assert.Equal("mine", Assert.Single(back.Clips).Name);
        Assert.False(File.Exists(Path.Combine(data, "library-location.txt")));
    }

    [Fact]
    public void LoadLibrary_RebasesPathsWhenTheFolderWasMovedByHand()
    {
        var original = Dir("original");
        var store = new ConfigStore(original);
        var clip = WriteFile(Path.Combine(store.ClipsDirectory, "x.wav"));
        var lib = store.LoadLibrary();
        lib.Clips.Add(new SoundClip { Name = "x", FilePath = clip });
        store.SaveLibrary(lib);

        var relocated = Path.Combine(_root, "relocated");
        Directory.Move(original, relocated);

        var reopened = new ConfigStore(relocated).LoadLibrary();
        Assert.Equal(Path.Combine(relocated, "clips", "x.wav"), reopened.Clips[0].FilePath);
        Assert.True(File.Exists(reopened.Clips[0].FilePath));
    }

    [Fact]
    public void UnreachableLibraryFolder_FallsBackForTheSessionButKeepsTheChoice()
    {
        var data = Dir("data");
        var target = Dir("usb");
        var store = new ConfigStore(data);
        store.MoveLibrary(store.LoadLibrary(), target);
        Directory.Delete(target, true);

        var restarted = new ConfigStore(data);

        Assert.Equal(data, restarted.LibraryDirectory);
        Assert.Equal(Path.GetFullPath(target), restarted.LibraryLocationError);
        Assert.True(File.Exists(Path.Combine(data, "library-location.txt")));
    }

    [Fact]
    public void RelinkMissingFiles_MatchesByNameAndByTheNameBeforeTheCopySuffix()
    {
        var store = new ConfigStore(Dir("data"));
        var found = Dir("found");
        WriteFile(Path.Combine(found, "sub", "airhorn.mp3"));
        WriteFile(Path.Combine(found, "applause.wav"));

        var lib = store.LoadLibrary();
        lib.Clips.Add(new SoundClip { Name = "a", FilePath = Path.Combine(_root, "gone", "airhorn.mp3") });
        lib.Clips.Add(new SoundClip { Name = "b", FilePath = Path.Combine(_root, "gone", "applause_1a2b3c.wav") });
        lib.Clips.Add(new SoundClip { Name = "c", FilePath = Path.Combine(_root, "gone", "nowhere.wav") });

        var (relinked, stillMissing) = store.RelinkMissingFiles(lib, found);

        Assert.Equal(2, relinked);
        Assert.Equal(1, stillMissing);
        Assert.Equal(Path.Combine(found, "sub", "airhorn.mp3"), lib.Clips[0].FilePath);
        Assert.Equal(Path.Combine(found, "applause.wav"), lib.Clips[1].FilePath);
    }

    [Fact]
    public void LibraryInfoAndCleanup_CountMissingExternalAndUnusedFiles()
    {
        var store = new ConfigStore(Dir("data"));
        var used = WriteFile(Path.Combine(store.ClipsDirectory, "used.wav"), 10);
        var unused = WriteFile(Path.Combine(store.ClipsDirectory, "tts", "old.wav"), 30);
        var external = WriteFile(Path.Combine(_root, "ext", "e.wav"));

        var lib = store.LoadLibrary();
        lib.Clips.Add(new SoundClip { FilePath = used });
        lib.Clips.Add(new SoundClip { FilePath = external });
        lib.Clips.Add(new SoundClip { FilePath = Path.Combine(_root, "missing.wav") });

        var info = store.GetLibraryInfo(lib);
        Assert.Equal(3, info.ClipCount);
        Assert.Equal(1, info.MissingCount);
        Assert.Equal(1, info.ExternalCount);
        Assert.Equal(1, info.UnusedCount);
        Assert.Equal(30, info.UnusedBytes);
        Assert.Equal(40, info.LibraryBytes);
        Assert.True(info.IsDefault);

        var (count, bytes) = store.RemoveUnusedFiles(lib, File.Delete);
        Assert.Equal(1, count);
        Assert.Equal(30, bytes);
        Assert.True(File.Exists(used));
        Assert.False(File.Exists(unused));
    }

    [Fact]
    public void ConsolidateExternalFiles_CopiesEachOriginalOnce()
    {
        var store = new ConfigStore(Dir("data"));
        var external = WriteFile(Path.Combine(_root, "ext", "e.wav"));
        var lib = store.LoadLibrary();
        lib.Clips.Add(new SoundClip { FilePath = external });
        lib.Clips.Add(new SoundClip { FilePath = external });

        Assert.Equal(2, store.ConsolidateExternalFiles(lib));
        Assert.Equal(lib.Clips[0].FilePath, lib.Clips[1].FilePath);
        Assert.True(ConfigStore.IsUnder(lib.Clips[0].FilePath, store.LibraryDirectory));
        Assert.True(File.Exists(external));
        Assert.Equal(0, store.GetLibraryInfo(lib).ExternalCount);
    }

    [Fact]
    public void ImportBackup_KeepsThisPcsDevicesSnapshotsFirstAndNeverOverwritesADifferentFile()
    {
        var source = new ConfigStore(Dir("source"));
        var s = source.LoadSettings();
        s.MicGainDb = 6f;
        s.PhysicalMicId = "mic-on-old-pc";
        s.RemoteToken = "old-token";
        source.SaveSettings(s);
        var audio = WriteFile(Path.Combine(source.ClipsDirectory, "boom.wav"), 12);
        var srcLib = source.LoadLibrary();
        srcLib.Clips.Add(new SoundClip { Name = "boom", FilePath = audio });
        srcLib.Clips.Add(new SoundClip { Name = "boom again", FilePath = audio });
        source.SaveLibrary(srcLib);
        var zip = Path.Combine(_root, "backup.zip");
        source.ExportBackupZip(zip, includeAudioFiles: true);

        var dest = new ConfigStore(Dir("dest"));
        var d = dest.LoadSettings();
        d.PhysicalMicId = "mic-here";
        d.RemoteToken = "this-pc-token";
        dest.SaveSettings(d);
        var clash = WriteFile(Path.Combine(dest.ClipsDirectory, "restored", "boom.wav"), 3);

        var (settings, library) = dest.ImportBackupZip(zip);

        Assert.Equal(6f, settings.MicGainDb);
        Assert.Equal("mic-here", settings.PhysicalMicId);
        Assert.Equal("this-pc-token", settings.RemoteToken);
        Assert.Equal(2, library.Clips.Count);
        Assert.NotEqual(clash, library.Clips[0].FilePath);
        Assert.Equal(3, new FileInfo(clash).Length);
        Assert.Equal(12, new FileInfo(library.Clips[0].FilePath).Length);
        Assert.Equal(library.Clips[0].FilePath, library.Clips[1].FilePath);
        Assert.NotEmpty(Directory.GetDirectories(Path.Combine(dest.DataDirectory, "backups"), "before-restore-*"));
    }

    [Fact]
    public void ImportBackup_RejectsAZipThatIsNotABackup()
    {
        var zip = Path.Combine(_root, "random.zip");
        Directory.CreateDirectory(_root);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(archive.CreateEntry("readme.txt").Open());
            w.Write("hello");
        }
        var store = new ConfigStore(Dir("data"));
        Assert.Throws<InvalidDataException>(() => store.ImportBackupZip(zip));
    }

    [Fact]
    public void GetLibraryInfo_PopulatesMissingClipIds()
    {
        var store = new ConfigStore(Dir("data"));
        var present = WriteFile(Path.Combine(store.ClipsDirectory, "ok.wav"), 16);
        var lib = store.LoadLibrary();
        var okClip = new SoundClip { Name = "ok", FilePath = present };
        var missingClip = new SoundClip { Name = "missing", FilePath = Path.Combine(_root, "gone.wav") };
        lib.Clips.Add(okClip);
        lib.Clips.Add(missingClip);

        var info = store.GetLibraryInfo(lib);
        Assert.Equal(1, info.MissingCount);
        Assert.Equal([missingClip.Id], info.MissingClipIds);
    }

    [Fact]
    public void ImportBackup_SameFileNameWithDifferentContent_KeepsBothWithoutCollision()
    {
        var source = new ConfigStore(Dir("source"));
        var extA = WriteFile(Path.Combine(_root, "a", "dup.wav"), 11);
        var extB = WriteFile(Path.Combine(_root, "b", "dup.wav"), 22);
        var srcLib = source.LoadLibrary();
        srcLib.Clips.Add(new SoundClip { Name = "dupA", FilePath = extA });
        srcLib.Clips.Add(new SoundClip { Name = "dupB", FilePath = extB });
        source.SaveLibrary(srcLib);

        var zip = Path.Combine(_root, "dups.zip");
        source.ExportBackupZip(zip, includeAudioFiles: true);

        var dest = new ConfigStore(Dir("dest"));
        var (_, restored) = dest.ImportBackupZip(zip);

        Assert.Equal(2, restored.Clips.Count);
        Assert.NotEqual(restored.Clips[0].FilePath, restored.Clips[1].FilePath);
        Assert.Equal(11, new FileInfo(restored.Clips[0].FilePath).Length);
        Assert.Equal(22, new FileInfo(restored.Clips[1].FilePath).Length);
    }
}

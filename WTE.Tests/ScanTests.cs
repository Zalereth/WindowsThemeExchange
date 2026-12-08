using WTE.Core;

namespace WTE.Tests;

public class ScanTests
{
    /// <summary>A PNG header with the given size, padded to look like a big picture.</summary>
    static byte[] Png(int w, int h, int pad = 0)
    {
        var b = new byte[33 + pad];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        b[16] = (byte)(w >> 24); b[17] = (byte)(w >> 16); b[18] = (byte)(w >> 8); b[19] = (byte)w;
        b[20] = (byte)(h >> 24); b[21] = (byte)(h >> 16); b[22] = (byte)(h >> 8); b[23] = (byte)h;
        return b;
    }

    /// <summary>A JPEG with an APP0 segment before its frame header.</summary>
    static byte[] Jpeg(int w, int h) =>
    [
        0xFF, 0xD8,
        0xFF, 0xE0, 0x00, 0x06, (byte)'J', (byte)'F', (byte)'I', (byte)'F',
        0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
    ];

    static string Temp()
    {
        var d = Path.Combine(Path.GetTempPath(), "wte-scan-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void ReadsPictureSizes()
    {
        var d = Temp();
        try
        {
            File.WriteAllBytes(Path.Combine(d, "a.png"), Png(3840, 2160));
            File.WriteAllBytes(Path.Combine(d, "b.jpg"), Jpeg(1920, 1080));
            Assert.Equal((3840, 2160), PackInspector.ImageSize(Path.Combine(d, "a.png")));
            Assert.Equal((1920, 1080), PackInspector.ImageSize(Path.Combine(d, "b.jpg")));
        }
        finally { Directory.Delete(d, true); }
    }

    [Fact]
    public void TellsWallpapersFromOtherPictures()
    {
        var d = Temp();
        try
        {
            void Write(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(d, name), bytes);
            Write("mountains.png", Png(2560, 1440));
            Write("phone.png", Png(1080, 2400));              // tall: a phone picture
            Write("small.png", Png(800, 600));
            Write("Screenshot 2026-12-01.png", Png(2560, 1440));
            Assert.True(PackInspector.IsWallpaper(Path.Combine(d, "mountains.png")));
            Assert.False(PackInspector.IsWallpaper(Path.Combine(d, "phone.png")));
            Assert.False(PackInspector.IsWallpaper(Path.Combine(d, "small.png")));
            Assert.False(PackInspector.IsWallpaper(Path.Combine(d, "Screenshot 2026-12-01.png")));
        }
        finally { Directory.Delete(d, true); }
    }

    [Fact]
    public void FindsLooseWallpapersIconsAndPointers()
    {
        var d = Temp();
        try
        {
            File.WriteAllBytes(Path.Combine(d, "forest.png"), Png(1920, 1080));
            File.WriteAllBytes(Path.Combine(d, "city.jpg"), Jpeg(3840, 2160));
            foreach (var n in new[] { "computer", "user-trash", "user-trash-full", "network", "folder", "drive-harddisk", "music", "video" })
                File.WriteAllBytes(Path.Combine(d, n + ".ico"), [0, 0, 1, 0]);
            foreach (var n in new[] { "normal", "help", "working", "busy", "text", "unavailable", "link" })
                File.WriteAllBytes(Path.Combine(d, n + ".cur"), [0, 0, 2, 0]);
            File.WriteAllText(Path.Combine(d, "notes.txt"), "not a theme");

            var found = PackInspector.Find(d, null);
            var name = Path.GetFileName(d);
            var walls = Assert.Single(found, f => f.Title == $"Wallpapers in {name}");
            Assert.Equal(2, walls.Wallpapers.Count);
            Assert.Equal("Wallpaper pack", walls.Kind);
            var icons = Assert.Single(found, f => f.Title == $"Icons in {name}");
            Assert.Equal(8, icons.IconSets.Single().Count);
            Assert.Contains(DesktopIcon.Drives, icons.IconSets.Single().Desktop.Keys);
            Assert.Single(found, f => f.Title == $"Pointers in {name}" && f.CursorSets.Count == 1);
            // The originals stay where they were.
            Assert.True(File.Exists(Path.Combine(d, "forest.png")));
        }
        finally
        {
            Directory.Delete(d, true);
            foreach (var s in Directory.Exists(PackInspector.ScanFolder) ? Directory.GetDirectories(PackInspector.ScanFolder, "* in wte-scan-*") : [])
                try { Directory.Delete(s, true); } catch (Exception) { }
        }
    }
}

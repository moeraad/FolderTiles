using System.IO;

namespace FolderTiles;

/// <summary>A folder of empty sample files so the app has something to show when no folder is given.</summary>
internal static class DemoFolder
{
    private static readonly string[] SampleFiles =
    {
        "Notes.txt", "Report.docx", "Budget.xlsx", "Photo.png", "Song.mp3", "Archive.zip",
        "Readme.md", "Data.csv", "Script.ps1", "Slides.pptx", "Invoice.pdf", "Clip.mp4",
    };

    public static string Ensure()
    {
        var demo = Path.Combine(AppContext.BaseDirectory, "DemoFolder");
        Directory.CreateDirectory(demo);
        Directory.CreateDirectory(Path.Combine(demo, "Sub folder"));
        foreach (var name in SampleFiles)
        {
            var path = Path.Combine(demo, name);
            if (!File.Exists(path)) File.WriteAllText(path, string.Empty);
        }
        return demo;
    }
}

using System.Diagnostics;
using System.IO;
using PulseBoost.Models;
using PulseBoost.Native;

namespace PulseBoost.Services;

public sealed class LargeFileItem
{
    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public string FolderPath { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTime LastModified { get; init; }

    public string SizeDisplay => DiskCleanCategory.FormatBytes(SizeBytes);
    public string DateDisplay => LastModified.ToString("yyyy-MM-dd");
}

public sealed class LargeFileHunterService
{
    private static readonly HashSet<string> SkippedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows",
        "$Recycle.Bin",
        "System Volume Information",
        "Recovery",
        "ProgramData"
    };

    public static List<string> GetAvailableDrives()
    {
        var drives = new List<string>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable))
                    drives.Add(d.Name);
            }
        }
        catch { }

        if (drives.Count == 0)
            drives.Add(@"C:\");
        return drives;
    }

    public async Task<List<LargeFileItem>> ScanDriveAsync(
        string rootPath,
        long minBytes,
        int maxResults = 60,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var found = new List<LargeFileItem>();
            var stack = new Stack<string>();
            stack.Push(rootPath);
            int scannedDirs = 0;

            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested) break;
                var current = stack.Pop();
                scannedDirs++;

                if (scannedDirs % 150 == 0)
                    progress?.Report(Loc.Format("LargeScanProgress", scannedDirs, found.Count));

                try
                {
                    foreach (var file in Directory.EnumerateFiles(current))
                    {
                        if (ct.IsCancellationRequested) break;
                        try
                        {
                            var fi = new FileInfo(file);
                            if (fi.Length >= minBytes)
                            {
                                found.Add(new LargeFileItem
                                {
                                    Name = fi.Name,
                                    FullPath = fi.FullName,
                                    FolderPath = fi.DirectoryName ?? string.Empty,
                                    SizeBytes = fi.Length,
                                    LastModified = fi.LastWriteTime
                                });
                            }
                        }
                        catch { }
                    }

                    foreach (var sub in Directory.EnumerateDirectories(current))
                    {
                        if (ct.IsCancellationRequested) break;
                        try
                        {
                            var di = new DirectoryInfo(sub);
                            if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                                continue;

                            // Skip critical OS root folders on C:\ so users don't accidentally delete system files
                            if (string.Equals(current.TrimEnd('\\'), Path.GetPathRoot(current)?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) &&
                                SkippedFolderNames.Contains(di.Name))
                                continue;

                            stack.Push(sub);
                        }
                        catch { }
                    }
                }
                catch { }
            }

            return found
                .OrderByDescending(f => f.SizeBytes)
                .Take(maxResults)
                .ToList();
        }, ct);
    }

    public static void OpenFileLocation(string fullPath)
    {
        try
        {
            if (File.Exists(fullPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{fullPath}\"",
                    UseShellExecute = true
                });
            }
        }
        catch { }
    }

    public static bool RecycleFile(string fullPath) => Win32Api.MoveFileToRecycleBin(fullPath);
}

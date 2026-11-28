using System.IO;
using System.Runtime.InteropServices;
using PulseBoost.Models;
using PulseBoost.Native;

namespace PulseBoost.Services;

public sealed class DiskCleanerService
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    public List<DiskCleanCategory> CreateCategories() =>
    [
        new() { Id = "user_temp", SafetyTagKey = "TagSafe", IsSelected = true },
        new() { Id = "win_temp", SafetyTagKey = "TagSafe", IsSelected = true },
        new() { Id = "win_update", SafetyTagKey = "TagSafe", IsSelected = true },
        new() { Id = "crash_logs", SafetyTagKey = "TagSafe", IsSelected = true },
        new() { Id = "recycle_bin", SafetyTagKey = "TagCaution", IsCaution = true, IsSelected = false },
        new() { Id = "browser_cache", SafetyTagKey = "TagSafe", IsSelected = true },
        new() { Id = "gpu_shader", SafetyTagKey = "TagOptional", IsCaution = true, IsSelected = false }
    ];

    public async Task ScanCategoriesAsync(IEnumerable<DiskCleanCategory> categories, IProgress<string>? progress = null)
    {
        var list = categories.ToList();
        await Task.Run(() =>
        {
            foreach (var cat in list)
            {
                progress?.Report(Loc.Format("CleanerScanning", cat.Title));
                if (cat.Id == "recycle_bin")
                {
                    var (bytes, count) = QueryRecycleBin();
                    cat.SizeBytes = bytes;
                    cat.FileCount = count;
                    if (count > 0) cat.SetLocalizedStatus("CatItemsCount", count);
                    else cat.SetLocalizedStatus("CatClean");
                    continue;
                }

                long totalBytes = 0;
                int totalFiles = 0;
                foreach (var dir in GetDirectoriesForCategory(cat.Id))
                {
                    if (!Directory.Exists(dir)) continue;
                    var (b, c) = MeasureDirectory(dir);
                    totalBytes += b;
                    totalFiles += c;
                }

                cat.SizeBytes = totalBytes;
                cat.FileCount = totalFiles;
                if (totalFiles > 0) cat.SetLocalizedStatus("CatFilesCount", totalFiles);
                else cat.SetLocalizedStatus("CatClean");
            }
        });
    }

    public async Task<CleanResult> CleanSelectedAsync(IEnumerable<DiskCleanCategory> categories, IProgress<string>? progress = null)
    {
        var selected = categories.Where(c => c.IsSelected).ToList();
        return await Task.Run(() =>
        {
            long totalFreed = 0;
            int totalDeleted = 0;
            int totalSkipped = 0;
            var logs = new List<string>();

            foreach (var cat in selected)
            {
                progress?.Report(Loc.Format("CleanerCleaning", cat.Title));

                if (cat.Id == "recycle_bin")
                {
                    var (beforeBytes, beforeCount) = QueryRecycleBin();
                    uint flags = Win32Api.SHERB_NOCONFIRMATION | Win32Api.SHERB_NOPROGRESSUI | Win32Api.SHERB_NOSOUND;
                    Win32Api.SHEmptyRecycleBin(IntPtr.Zero, null, flags);
                    var (afterBytes, afterCount) = QueryRecycleBin();
                    long freed = Math.Max(0, beforeBytes - afterBytes);
                    int deleted = Math.Max(0, beforeCount - afterCount);
                    totalFreed += freed;
                    totalDeleted += deleted;
                    cat.SizeBytes = afterBytes;
                    cat.FileCount = afterCount;
                    cat.SetLocalizedStatus("CatCleaned");
                    logs.Add(Loc.Format("LogRecycleEmptied", DiskCleanCategory.FormatBytes(freed)));
                    continue;
                }

                long catFreed = 0;
                int catDeleted = 0;
                int catSkipped = 0;

                foreach (var dir in GetDirectoriesForCategory(cat.Id))
                {
                    if (!Directory.Exists(dir)) continue;
                    var (freed, deleted, skipped) = CleanDirectoryContents(dir);
                    catFreed += freed;
                    catDeleted += deleted;
                    catSkipped += skipped;
                }

                totalFreed += catFreed;
                totalDeleted += catDeleted;
                totalSkipped += catSkipped;

                long remBytes = 0;
                int remFiles = 0;
                foreach (var dir in GetDirectoriesForCategory(cat.Id))
                {
                    if (!Directory.Exists(dir)) continue;
                    var (b, c) = MeasureDirectory(dir);
                    remBytes += b;
                    remFiles += c;
                }

                cat.SizeBytes = remBytes;
                cat.FileCount = remFiles;
                if (catDeleted > 0) cat.SetLocalizedStatus("CatCleanedAmount", DiskCleanCategory.FormatBytes(catFreed));
                else cat.SetLocalizedStatus("CatClean");

                if (catFreed > 0)
                    logs.Add(Loc.Format("LogCatCleaned", cat.Title, DiskCleanCategory.FormatBytes(catFreed), catDeleted));
            }

            if (logs.Count == 0)
                logs.Add(Loc.Get("LogCleanerNone"));

            return new CleanResult
            {
                FreedBytes = totalFreed,
                DeletedFiles = totalDeleted,
                SkippedFiles = totalSkipped,
                Logs = logs
            };
        });
    }

    private static IEnumerable<string> GetDirectoriesForCategory(string id)
    {
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        return id switch
        {
            "user_temp" => [Path.GetTempPath()],
            "win_temp" => [Path.Combine(winDir, "Temp")],
            "win_update" =>
            [
                Path.Combine(winDir, "SoftwareDistribution", "Download"),
                Path.Combine(winDir, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache")
            ],
            "crash_logs" =>
            [
                Path.Combine(localApp, "CrashDumps"),
                Path.Combine(winDir, "Minidump"),
                Path.Combine(progData, "Microsoft", "Windows", "WER", "ReportArchive"),
                Path.Combine(progData, "Microsoft", "Windows", "WER", "ReportQueue")
            ],
            "browser_cache" =>
            [
                Path.Combine(localApp, "Google", "Chrome", "User Data", "Default", "Cache", "Cache_Data"),
                Path.Combine(localApp, "Google", "Chrome", "User Data", "Default", "Code Cache"),
                Path.Combine(localApp, "Microsoft", "Edge", "User Data", "Default", "Cache", "Cache_Data"),
                Path.Combine(localApp, "Microsoft", "Edge", "User Data", "Default", "Code Cache"),
                Path.Combine(localApp, "BraveSoftware", "Brave-Browser", "User Data", "Default", "Cache", "Cache_Data"),
                Path.Combine(localApp, "Opera Software", "Opera GX Stable", "Cache", "Cache_Data"),
                Path.Combine(roamingApp, "Opera Software", "Opera Stable", "Cache", "Cache_Data")
            ],
            "gpu_shader" =>
            [
                Path.Combine(localApp, "D3DSCache"),
                Path.Combine(localApp, "NVIDIA", "DXCache"),
                Path.Combine(localApp, "NVIDIA", "GLCache"),
                Path.Combine(localApp, "AMD", "DxCache")
            ],
            _ => []
        };
    }

    private static (long Bytes, int Count) MeasureDirectory(string rootDir)
    {
        long bytes = 0;
        int count = 0;
        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                {
                    try
                    {
                        var fi = new FileInfo(file);
                        bytes += fi.Length;
                        count++;
                    }
                    catch { }
                }

                foreach (var sub in Directory.EnumerateDirectories(current))
                {
                    try
                    {
                        var di = new DirectoryInfo(sub);
                        if ((di.Attributes & FileAttributes.ReparsePoint) == 0)
                            stack.Push(sub);
                    }
                    catch { }
                }
            }
            catch { }
        }

        return (bytes, count);
    }

    private static (long Freed, int Deleted, int Skipped) CleanDirectoryContents(string rootDir)
    {
        long freed = 0;
        int deleted = 0;
        int skipped = 0;

        try
        {
            foreach (var file in Directory.EnumerateFiles(rootDir, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            }))
            {
                try
                {
                    var fi = new FileInfo(file);
                    long len = fi.Length;
                    if (fi.IsReadOnly)
                        fi.IsReadOnly = false;
                    fi.Delete();
                    freed += len;
                    deleted++;
                }
                catch
                {
                    skipped++;
                }
            }

            foreach (var sub in Directory.EnumerateDirectories(rootDir))
            {
                try
                {
                    var di = new DirectoryInfo(sub);
                    if ((di.Attributes & FileAttributes.ReparsePoint) == 0)
                        Directory.Delete(sub, true);
                }
                catch { }
            }
        }
        catch { }

        return (freed, deleted, skipped);
    }

    private static (long Bytes, int Count) QueryRecycleBin()
    {
        try
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            if (SHQueryRecycleBin(null, ref info) == 0)
                return (Math.Max(0, info.i64Size), (int)Math.Max(0, info.i64NumItems));
        }
        catch { }
        return (0, 0);
    }
}

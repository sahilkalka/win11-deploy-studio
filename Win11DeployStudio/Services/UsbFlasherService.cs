using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Win11DeployStudio.Models;

namespace Win11DeployStudio.Services
{
    public class UsbFormatCheck
    {
        public bool NeedsFormat { get; set; }
        public string Reason { get; set; }
    }

    public class UsbFlasherService
    {
        private const int LargeFileThresholdBytes = 8 * 1024 * 1024;
        private const int LargeCopyBufferBytes = 4 * 1024 * 1024;
        private const int SmallCopyBufferBytes = 128 * 1024;
        private const int MaxSmallFileParallelism = 6;

        private sealed class CopyEntry
        {
            public string SourcePath;
            public string DestPath;
            public long Length;
        }

        private sealed class FormattedUsbLayout
        {
            public string BootRoot;
            public string DataRoot;
            public bool IsDualPartition;
        }

        public async Task<List<UsbDiskInfo>> GetUsbDisksAsync(CancellationToken ct)
        {
            string ps =
                "$list = @(); " +
                "$disks = Get-Disk | Where-Object { $_.BusType -eq 'USB' -and -not $_.IsBoot -and -not $_.IsSystem -and $_.OperationalStatus -eq 'Online' -and $_.Size -gt 0 } | Sort-Object Number; " +
                "foreach ($d in $disks) { " +
                "  $parts = Get-Partition -DiskNumber $d.Number -ErrorAction SilentlyContinue; " +
                "  $letters = ($parts | Where-Object { $_.DriveLetter } | ForEach-Object { $_.DriveLetter + ':' }) -join ', '; " +
                "  if (-not $letters) { $letters = '(none)' }; " +
                "  $fs = ($parts | ForEach-Object { $v = Get-Volume -Partition $_ -ErrorAction SilentlyContinue; if ($v -and $v.FileSystem) { $v.FileSystem } } | Select-Object -Unique) -join ', '; " +
                "  if (-not $fs) { $fs = '(unformatted)' }; " +
                "  $list += [pscustomobject]@{ DiskNumber=[int]$d.Number; FriendlyName=$d.FriendlyName; SizeGB=[math]::Round($d.Size/1GB,2); SizeBytes=[int64]$d.Size; PartitionStyle=[string]$d.PartitionStyle; FileSystem=$fs; DriveLetters=$letters; IsReadOnly=[bool]$d.IsReadOnly }; " +
                "}; " +
                "ConvertTo-Json -InputObject @($list) -Compress";

            var res = await ProcessRunner.RunAsync("powershell.exe",
                "-NoProfile -Command \"" + ps.Replace("\"", "\\\"") + "\"",
                null, ct);
            if (res.ExitCode != 0 || res.Lines.Count == 0)
            {
                return new List<UsbDiskInfo>();
            }
            string json = string.Join("", res.Lines).Trim();
            if (string.IsNullOrEmpty(json) || json == "null")
            {
                return new List<UsbDiskInfo>();
            }
            var ser = new JavaScriptSerializer();
            var items = ser.Deserialize<List<UsbDiskInfo>>(json);
            return items ?? new List<UsbDiskInfo>();
        }

        public static UsbFormatCheck CheckFormatRequirement(UsbDiskInfo disk, bool secureBootMode)
        {
            return CheckFormatRequirement(disk, secureBootMode, false);
        }

        public static UsbFormatCheck CheckFormatRequirement(UsbDiskInfo disk, bool secureBootMode, bool useSingleFat32Split)
        {
            var check = new UsbFormatCheck();
            if (disk == null)
            {
                check.NeedsFormat = true;
                check.Reason = "No USB disk selected.";
                return check;
            }

            bool dualPartition = secureBootMode && !useSingleFat32Split;
            string reqPart = secureBootMode ? "GPT" : "MBR";
            string fsText = disk.FileSystem ?? "";

            if (!string.Equals(disk.PartitionStyle, reqPart, StringComparison.OrdinalIgnoreCase))
            {
                check.NeedsFormat = true;
                check.Reason = string.Format("Format required: current partition style is {0} ({1} needed).", disk.PartitionStyle, reqPart);
                return check;
            }

            if (dualPartition)
            {
                bool hasFat = fsText.IndexOf("FAT32", StringComparison.OrdinalIgnoreCase) >= 0;
                bool hasNtfs = fsText.IndexOf("NTFS", StringComparison.OrdinalIgnoreCase) >= 0;
                string[] letters = (disk.DriveLetters ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (!hasFat || !hasNtfs || letters.Length < 2)
                {
                    check.NeedsFormat = true;
                    check.Reason = string.Format("Format recommended: current layout is {0} (Dual-Partition GPT FAT32 + NTFS avoids slow .swm splitting).", fsText);
                    return check;
                }
                check.NeedsFormat = false;
                check.Reason = "USB already matches Dual-Partition GPT (FAT32 boot + NTFS payload) — fast direct flash ready.";
                return check;
            }

            string reqFs = secureBootMode ? "FAT32" : "NTFS";
            if (!string.Equals(fsText, reqFs, StringComparison.OrdinalIgnoreCase))
            {
                check.NeedsFormat = true;
                check.Reason = string.Format("Format required: current file system is {0} ({1} needed).", fsText, reqFs);
                return check;
            }
            if (string.IsNullOrEmpty(disk.DriveLetters) || disk.DriveLetters == "(none)")
            {
                check.NeedsFormat = true;
                check.Reason = "Format required: no drive letter assigned.";
                return check;
            }
            check.NeedsFormat = false;
            check.Reason = string.Format("USB already matches {0} / {1} (reformat recommended for clean boot).", reqPart, reqFs);
            return check;
        }

        public async Task<string> FlashUsbAsync(
            UsbFlashConfig config,
            UsbDiskInfo disk,
            DeployLogger logger,
            Action<ProgressState> onProgress,
            CancellationToken ct)
        {
            if (config == null) { throw new ArgumentNullException("config"); }
            if (disk == null) { throw new ArgumentNullException("disk"); }
            if (!File.Exists(config.IsoPath)) { throw new FileNotFoundException("ISO not found.", config.IsoPath); }
            if (disk.IsReadOnly) { throw new Exception("Selected USB drive is write-protected / read-only."); }
            if (disk.SizeBytes < 8L * 1024L * 1024L * 1024L) { throw new Exception("USB drive must be at least 8 GB."); }

            bool dualPartitionTarget = config.SecureBootMode && !config.UseSingleFat32Split;
            string label = string.IsNullOrWhiteSpace(config.VolumeLabel) ? "WIN11_USB" : config.VolumeLabel.Trim();
            if (config.UseSingleFat32Split && label.Length > 11) { label = label.Substring(0, 11); }
            if (!config.UseSingleFat32Split && label.Length > 32) { label = label.Substring(0, 32); }

            var sw = Stopwatch.StartNew();
            int totalSteps = 6;

            Action<int, string, int> reportPct = delegate(int stepNum, string title, int pctOverride)
            {
                int remaining = totalSteps - stepNum;
                int pct = pctOverride >= 0 ? pctOverride : (int)Math.Floor(((double)(stepNum - 1) / totalSteps) * 100.0);
                if (onProgress != null)
                {
                    onProgress(new ProgressState
                    {
                        CurrentStep = stepNum,
                        TotalSteps = totalSteps,
                        RemainingSteps = remaining,
                        Title = title,
                        PercentComplete = Math.Max(0, Math.Min(100, pct)),
                        Elapsed = sw.Elapsed
                    });
                }
            };

            Action<int, string> report = delegate(int stepNum, string title)
            {
                int remaining = totalSteps - stepNum;
                logger.Log(string.Format("=== [USB Step {0}/{1} | Remaining: {2} | Elapsed: {3}] {4} ===",
                    stepNum, totalSteps, remaining, sw.Elapsed.ToString(@"hh\:mm\:ss"), title));
                reportPct(stepNum, title, -1);
            };

            string isoDrive = null;
            try
            {
                // Step 1: Verify ISO, mount FIRST (before wiping USB!), compute boot payload size
                report(1, "Verify USB target & mount Windows 11 ISO");
                FileInfo isoInfo = new FileInfo(config.IsoPath);
                logger.Log(string.Format("[OK] ISO: {0} ({1:F2} GB)", isoInfo.Name, (double)isoInfo.Length / (1024.0 * 1024.0 * 1024.0)));
                logger.Log("[OK] Target USB: " + disk.DisplaySummary);
                string modeDesc = dualPartitionTarget
                    ? "UEFI + Secure Boot Dual-Partition GPT (1 GB FAT32 32K + NTFS 64K — No .swm split!)"
                    : (config.SecureBootMode
                        ? "UEFI + Secure Boot Single FAT32 32K + Split .swm"
                        : "Legacy BIOS / Non-Secure Boot (MBR + Active NTFS 64K)");
                logger.Log("[OK] Boot Mode : " + modeDesc);

                isoDrive = await MountIsoAsync(config.IsoPath, logger, ct);
                string srcWim = Path.Combine(isoDrive, "sources", "install.wim");
                string srcEsd = Path.Combine(isoDrive, "sources", "install.esd");
                string mainInstallFile = File.Exists(srcWim) ? srcWim : (File.Exists(srcEsd) ? srcEsd : null);
                if (mainInstallFile == null) { throw new Exception("Neither sources\\install.wim nor sources\\install.esd found in ISO."); }

                long installSize = new FileInfo(mainInstallFile).Length;
                string excludeName = Path.GetFileName(mainInstallFile);

                // Measure non-install payload upfront so FAT32 boot partition always fits cleanly
                long bootPayloadBytes = 0;
                List<CopyEntry> bootEntries = CollectCopyEntries(isoDrive, excludeName, out bootPayloadBytes);
                int bootPartitionMB = Math.Max(1280, (int)Math.Ceiling(bootPayloadBytes / (1024.0 * 1024.0)) + 256);
                if (dualPartitionTarget && disk.SizeBytes < ((long)bootPartitionMB * 1024L * 1024L + installSize + 256L * 1024L * 1024L))
                {
                    throw new Exception("USB drive does not have enough capacity for boot + install payload.");
                }

                // Step 2: Fast diskpart format (32K FAT32 / 64K NTFS, no PowerShell sleep)
                report(2, config.FormatDrive ? "Fast format USB partitions" : "Resolve existing USB partitions");
                FormattedUsbLayout layout;
                if (config.FormatDrive)
                {
                    layout = await FastFormatUsbDiskAsync(disk, dualPartitionTarget, config.SecureBootMode, bootPartitionMB, label, logger, ct);
                }
                else
                {
                    layout = await ResolveExistingLayoutAsync(disk, dualPartitionTarget, logger, ct);
                }

                bool needsSplit = config.SecureBootMode && !layout.IsDualPartition && installSize > 4294967295L;

                // Step 3: High-throughput pipelined copy of boot files + drivers + setup payloads
                report(3, "Stream EFI & Setup boot files to " + layout.BootRoot);
                long bootCopiedBase = 0;
                long totalCopyBytes = bootPayloadBytes + (layout.IsDualPartition || !needsSplit ? installSize : 0L);

                await CopyEntriesFastAsync(bootEntries, isoDrive, layout.BootRoot, delegate(long done, double mbps, TimeSpan eta)
                {
                    int pct = 33 + (int)Math.Round(((double)(bootCopiedBase + done) / Math.Max(1L, totalCopyBytes)) * 50.0);
                    reportPct(3, string.Format("Copying boot/setup ({0:F1} MB/s | {1:F2}/{2:F2} GB)",
                        mbps, (double)done / (1024.0 * 1024.0 * 1024.0), (double)totalCopyBytes / (1024.0 * 1024.0 * 1024.0)), pct);
                }, logger, ct);
                logger.Log(string.Format("[OK] Copied {0} boot/setup files ({1:F1} MB) to {2}",
                    bootEntries.Count, (double)bootPayloadBytes / (1024.0 * 1024.0), layout.BootRoot));

                // Step 4: Copy unsplit install.wim to NTFS Data partition (or split .swm if legacy single FAT32)
                report(4, layout.IsDualPartition
                    ? string.Format("Stream unsplit {0} ({1:F2} GB) directly to NTFS {2}", excludeName, (double)installSize / (1024.0 * 1024.0 * 1024.0), layout.DataRoot)
                    : (needsSplit ? "Split >4 GB install.wim into FAT32 .swm chunks" : "Stream install image & write MBR boot sector"));

                if (needsSplit)
                {
                    if (mainInstallFile.EndsWith(".esd", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new Exception("install.esd exceeds 4 GB and cannot be split directly as ESD. Disable Single-FAT32 compatibility mode to write install.esd directly to Dual-Partition NTFS.");
                    }
                    string usbSources = Path.Combine(layout.BootRoot, "sources");
                    Directory.CreateDirectory(usbSources);
                    string swmTarget = Path.Combine(usbSources, "install.swm");
                    int splitMB = config.SplitSizeMB > 0 ? config.SplitSizeMB : 3800;
                    logger.Log(string.Format("[INFO] Splitting {0:F2} GB install.wim into {1} MB .swm chunks on {2}...",
                        (double)installSize / (1024.0 * 1024.0 * 1024.0), splitMB, usbSources));
                    var splitRes = await ProcessRunner.RunAsync("dism.exe",
                        string.Format("/Split-Image /ImageFile:\"{0}\" /SWMFile:\"{1}\" /FileSize:{2}", mainInstallFile, swmTarget, splitMB),
                        delegate(string l) { logger.Log(l); }, ct);
                    if (splitRes.ExitCode != 0)
                    {
                        throw new Exception("dism /Split-Image failed with exit code " + splitRes.ExitCode + ".");
                    }
                    logger.Log("[OK] Split install.swm created successfully.");
                }
                else
                {
                    string targetRootForInstall = layout.IsDualPartition ? layout.DataRoot : layout.BootRoot;
                    string destInstallDir = Path.Combine(targetRootForInstall, "sources");
                    Directory.CreateDirectory(destInstallDir);
                    string destInstallPath = Path.Combine(destInstallDir, excludeName);
                    var singleList = new List<CopyEntry>
                    {
                        new CopyEntry { SourcePath = mainInstallFile, DestPath = destInstallPath, Length = installSize }
                    };

                    var copySw = Stopwatch.StartNew();
                    await CopyEntriesFastAsync(singleList, Path.GetDirectoryName(mainInstallFile), destInstallDir, delegate(long done, double mbps, TimeSpan eta)
                    {
                        int pct = 50 + (int)Math.Round(((double)(bootPayloadBytes + done) / Math.Max(1L, totalCopyBytes)) * 40.0);
                        reportPct(4, string.Format("Writing {0}: {1:F1} MB/s ({2:F2}/{3:F2} GB | ETA {4})",
                            excludeName, mbps, (double)done / (1024.0 * 1024.0 * 1024.0), (double)installSize / (1024.0 * 1024.0 * 1024.0),
                            eta.ToString(@"mm\:ss")), pct);
                    }, logger, ct);
                    copySw.Stop();
                    double avgSpeed = copySw.Elapsed.TotalSeconds > 0.1
                        ? ((double)installSize / (1024.0 * 1024.0)) / copySw.Elapsed.TotalSeconds
                        : 0;
                    logger.Log(string.Format("[OK] Wrote {0} directly to {1} in {2} ({3:F1} MB/s avg)",
                        excludeName, destInstallPath, copySw.Elapsed.ToString(@"mm\:ss"), avgSpeed));

                    if (!config.SecureBootMode)
                    {
                        string bootsect = Path.Combine(isoDrive, "boot", "bootsect.exe");
                        if (File.Exists(bootsect))
                        {
                            string targetDrive = layout.BootRoot.Substring(0, 2);
                            logger.Log("[INFO] Writing MBR boot sector via bootsect.exe /nt60 " + targetDrive + " /mbr ...");
                            await ProcessRunner.RunAsync(bootsect, string.Format("/nt60 {0} /mbr", targetDrive), delegate(string l) { logger.Log(l); }, ct);
                        }
                    }
                }

                // Step 5: Optional OOBE/TPM unattend overrides
                report(5, "Apply optional USB OOBE / TPM unattend overrides");
                if (config.PatchOobeBypassOnUsb || config.PatchTpmBypassOnUsb || config.PatchDisableBitLockerOnUsb)
                {
                    string usbUnattendBoot = Path.Combine(layout.BootRoot, "autounattend.xml");
                    if (!File.Exists(usbUnattendBoot))
                    {
                        string xml = IsoBuilderService.BuildAutounattendXml(false, config.PatchOobeBypassOnUsb, config.PatchTpmBypassOnUsb);
                        File.WriteAllText(usbUnattendBoot, xml, new UTF8Encoding(false));
                        if (layout.IsDualPartition && !string.IsNullOrEmpty(layout.DataRoot))
                        {
                            File.WriteAllText(Path.Combine(layout.DataRoot, "autounattend.xml"), xml, new UTF8Encoding(false));
                        }
                        logger.Log("[OK] Wrote autounattend.xml OOBE/TPM overrides to USB.");
                    }
                    else
                    {
                        logger.Log("[INFO] Preserved existing customized autounattend.xml on USB.");
                    }
                }

                // Step 6: Verify boot files & install payload on USB
                report(6, "Verify EFI/boot & install payload across USB partitions");
                var requiredBoot = new List<string>
                {
                    @"EFI\BOOT\BOOTX64.EFI",
                    @"EFI\MICROSOFT\BOOT\BCD",
                    @"sources\boot.wim"
                };
                if (!config.SecureBootMode) { requiredBoot.Add("bootmgr"); }
                foreach (string rel in requiredBoot)
                {
                    string p = Path.Combine(layout.BootRoot, rel);
                    if (!File.Exists(p))
                    {
                        throw new Exception("USB boot verification failed — missing: " + p);
                    }
                    logger.Log("[Verify] OK: " + p);
                }

                string payloadCheckRoot = layout.IsDualPartition ? layout.DataRoot : layout.BootRoot;
                bool hasImg = File.Exists(Path.Combine(payloadCheckRoot, @"sources\install.wim")) ||
                              File.Exists(Path.Combine(payloadCheckRoot, @"sources\install.swm")) ||
                              File.Exists(Path.Combine(payloadCheckRoot, @"sources\install.esd"));
                if (!hasImg) { throw new Exception("USB verification failed — no install.wim/swm/esd in " + payloadCheckRoot + "sources\\."); }
                logger.Log("[Verify] Windows install payload verified on " + payloadCheckRoot);

                sw.Stop();
                if (onProgress != null)
                {
                    onProgress(new ProgressState { CurrentStep = totalSteps, TotalSteps = totalSteps, RemainingSteps = 0, Title = "USB Ready", PercentComplete = 100, Elapsed = sw.Elapsed });
                }
                string summaryRoot = layout.IsDualPartition
                    ? string.Format("{0} (FAT32 Boot) + {1} (NTFS Payload)", layout.BootRoot, layout.DataRoot)
                    : layout.BootRoot;
                logger.Log(string.Format("=== USB FLASH COMPLETED on {0} in {1} ===", summaryRoot, sw.Elapsed.ToString(@"hh\:mm\:ss")));
                return layout.BootRoot;
            }
            finally
            {
                if (!string.IsNullOrEmpty(config.IsoPath))
                {
                    ProcessRunner.RunSync("powershell.exe",
                        "-NoProfile -Command \"Dismount-DiskImage -ImagePath '" + config.IsoPath.Replace("'", "''") + "' -ErrorAction SilentlyContinue | Out-Null\"");
                }
            }
        }

        public async Task EjectUsbAsync(string driveLetter, DeployLogger logger, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(driveLetter)) { return; }
            string dl = driveLetter.Trim().TrimEnd('\\', ':');
            string ps = string.Format("(New-Object -ComObject Shell.Application).Namespace(17).ParseName('{0}:').InvokeVerb('Eject')", dl);
            await ProcessRunner.RunAsync("powershell.exe", "-NoProfile -Command \"" + ps.Replace("\"", "\\\"") + "\"", null, ct);
            logger.Log("[OK] Sent Eject signal to drive " + dl + ":");
        }

        private static List<CopyEntry> CollectCopyEntries(string sourceRoot, string excludeRootInstallName, out long totalBytes)
        {
            var entries = new List<CopyEntry>();
            long sum = 0;
            string normSrc = sourceRoot.TrimEnd('\\') + "\\";
            string excludedFull = string.IsNullOrEmpty(excludeRootInstallName)
                ? null
                : Path.Combine(normSrc, "sources", excludeRootInstallName);

            foreach (string file in Directory.GetFiles(normSrc, "*", SearchOption.AllDirectories))
            {
                if (excludedFull != null && string.Equals(file, excludedFull, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var fi = new FileInfo(file);
                sum += fi.Length;
                entries.Add(new CopyEntry
                {
                    SourcePath = file,
                    DestPath = file.Substring(normSrc.Length),
                    Length = fi.Length
                });
            }
            totalBytes = sum;
            return entries;
        }

        private static async Task CopyEntriesFastAsync(
            List<CopyEntry> entries,
            string srcBase,
            string destRoot,
            Action<long, double, TimeSpan> onProgress,
            DeployLogger logger,
            CancellationToken ct)
        {
            string normDest = destRoot.TrimEnd('\\') + "\\";
            var small = new List<CopyEntry>();
            var large = new List<CopyEntry>();
            var dirCache = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            long totalBytes = 0;
            foreach (var e in entries)
            {
                totalBytes += e.Length;
                string relPath = e.DestPath;
                if (Path.IsPathRooted(relPath))
                {
                    relPath = Path.GetFileName(relPath);
                }
                string fullDst = Path.Combine(normDest, relPath);
                string dstDir = Path.GetDirectoryName(fullDst);
                if (!string.IsNullOrEmpty(dstDir) && dirCache.Add(dstDir))
                {
                    Directory.CreateDirectory(dstDir);
                }
                var resolved = new CopyEntry { SourcePath = e.SourcePath, DestPath = fullDst, Length = e.Length };
                if (e.Length >= LargeFileThresholdBytes) { large.Add(resolved); }
                else { small.Add(resolved); }
            }

            long bytesDone = 0;
            var sw = Stopwatch.StartNew();
            long lastReportMs = -500;
            object progLock = new object();

            Action<long> addProgress = delegate(long delta)
            {
                long cur = Interlocked.Add(ref bytesDone, delta);
                long elapsedMs = sw.ElapsedMilliseconds;
                if (elapsedMs - Interlocked.Read(ref lastReportMs) >= 250 || cur >= totalBytes)
                {
                    lock (progLock)
                    {
                        if (elapsedMs - lastReportMs >= 250 || cur >= totalBytes)
                        {
                            lastReportMs = elapsedMs;
                            double sec = Math.Max(0.05, elapsedMs / 1000.0);
                            double mbps = ((double)cur / (1024.0 * 1024.0)) / sec;
                            long remBytes = Math.Max(0L, totalBytes - cur);
                            double bytesPerSec = cur / sec;
                            TimeSpan eta = bytesPerSec > 1024.0 ? TimeSpan.FromSeconds(remBytes / bytesPerSec) : TimeSpan.Zero;
                            if (onProgress != null) { onProgress(cur, mbps, eta); }
                        }
                    }
                }
            };

            if (small.Count > 0)
            {
                var sem = new SemaphoreSlim(MaxSmallFileParallelism);
                var tasks = new List<Task>(small.Count);
                foreach (var item in small)
                {
                    CopyEntry entry = item;
                    tasks.Add(Task.Run(async delegate
                    {
                        await sem.WaitAsync(ct);
                        try
                        {
                            await CopySmallFileAsync(entry.SourcePath, entry.DestPath, entry.Length, addProgress, ct);
                        }
                        finally
                        {
                            sem.Release();
                        }
                    }, ct));
                }
                await Task.WhenAll(tasks);
                sem.Dispose();
            }

            foreach (var big in large)
            {
                ct.ThrowIfCancellationRequested();
                await CopyLargeFilePipelinedAsync(big.SourcePath, big.DestPath, big.Length, addProgress, ct);
            }
        }

        private static async Task CopySmallFileAsync(string srcPath, string dstPath, long len, Action<long> addProgress, CancellationToken ct)
        {
            if (File.Exists(dstPath)) { File.SetAttributes(dstPath, FileAttributes.Normal); }
            using (var src = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.Read, SmallCopyBufferBytes, FileOptions.SequentialScan | FileOptions.Asynchronous))
            using (var dst = new FileStream(dstPath, FileMode.Create, FileAccess.Write, FileShare.None, SmallCopyBufferBytes, FileOptions.Asynchronous))
            {
                if (len > 0)
                {
                    dst.SetLength(len);
                    dst.Position = 0;
                }
                byte[] buf = new byte[SmallCopyBufferBytes];
                int read;
                while ((read = await src.ReadAsync(buf, 0, buf.Length, ct)) > 0)
                {
                    await dst.WriteAsync(buf, 0, read, ct);
                    addProgress(read);
                }
                await dst.FlushAsync(ct);
            }
        }

        private static async Task CopyLargeFilePipelinedAsync(string srcPath, string dstPath, long len, Action<long> addProgress, CancellationToken ct)
        {
            if (File.Exists(dstPath)) { File.SetAttributes(dstPath, FileAttributes.Normal); }
            byte[] bufA = new byte[LargeCopyBufferBytes];
            byte[] bufB = new byte[LargeCopyBufferBytes];

            using (var src = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.Read, LargeCopyBufferBytes, FileOptions.SequentialScan | FileOptions.Asynchronous))
            using (var dst = new FileStream(dstPath, FileMode.Create, FileAccess.Write, FileShare.None, LargeCopyBufferBytes, FileOptions.Asynchronous))
            {
                if (len > 0)
                {
                    // Pre-allocate target file upfront so FAT32/NTFS allocates contiguous clusters once
                    dst.SetLength(len);
                    dst.Position = 0;
                }

                int currentRead = await src.ReadAsync(bufA, 0, bufA.Length, ct);
                bool useAForWrite = true;

                while (currentRead > 0)
                {
                    byte[] writeBuf = useAForWrite ? bufA : bufB;
                    byte[] readBuf = useAForWrite ? bufB : bufA;
                    int bytesToWrite = currentRead;

                    Task writeTask = dst.WriteAsync(writeBuf, 0, bytesToWrite, ct);
                    Task<int> nextReadTask = src.ReadAsync(readBuf, 0, readBuf.Length, ct);

                    await Task.WhenAll(writeTask, nextReadTask);
                    addProgress(bytesToWrite);

                    currentRead = nextReadTask.Result;
                    useAForWrite = !useAForWrite;
                }

                dst.Flush(true);
            }
        }

        private static async Task<FormattedUsbLayout> FastFormatUsbDiskAsync(
            UsbDiskInfo disk,
            bool dualPartition,
            bool secureBoot,
            int bootPartitionMB,
            string label,
            DeployLogger logger,
            CancellationToken ct)
        {
            // Step 1: Use diskpart solely for clean + GPT/MBR partition table conversion (noerr avoids E_INVALIDARG if already GPT/MBR)
            string dpPath = Path.Combine(Path.GetTempPath(), string.Format("win11usb_clean_{0}.txt", disk.DiskNumber));
            var dp = new StringBuilder();
            dp.AppendLine("select disk " + disk.DiskNumber);
            dp.AppendLine("attributes disk clear readonly");
            dp.AppendLine("clean");
            dp.AppendLine(secureBoot ? "convert gpt noerr" : "convert mbr noerr");
            dp.AppendLine("exit");
            File.WriteAllText(dpPath, dp.ToString(), Encoding.ASCII);

            try
            {
                var dpRes = await ProcessRunner.RunAsync("diskpart.exe", string.Format("/s \"{0}\"", dpPath), delegate(string l) { logger.Log(l); }, ct);
                if (dpRes.ExitCode != 0)
                {
                    throw new Exception("diskpart.exe clean/convert failed with exit code " + dpRes.ExitCode + ".");
                }
            }
            finally
            {
                try { if (File.Exists(dpPath)) { File.Delete(dpPath); } } catch { }
            }

            // Step 2: Create partition(s) and format via PowerShell Storage cmdlets with 100ms volume readiness polling
            string safeLabel = label.Replace("'", "''");
            string waitVolFunc =
                "function Wait-Vol($part) { " +
                "  for ($i=0; $i -lt 50; $i++) { " +
                "    $v = Get-Volume -Partition $part -ErrorAction SilentlyContinue; " +
                "    if ($v) { return }; " +
                "    Start-Sleep -Milliseconds 100 " +
                "  } " +
                "}; ";

            string psCmd;
            if (dualPartition)
            {
                psCmd =
                    "$ErrorActionPreference = 'Stop'; " + waitVolFunc +
                    string.Format("$p1 = New-Partition -DiskNumber {0} -Size {1}MB -AssignDriveLetter; ", disk.DiskNumber, bootPartitionMB) +
                    "Wait-Vol $p1; " +
                    "Format-Volume -Partition $p1 -FileSystem FAT32 -AllocationUnitSize 16384 -NewFileSystemLabel 'W11BOOT_EFI' -Confirm:$false | Out-Null; " +
                    string.Format("$p2 = New-Partition -DiskNumber {0} -UseMaximumSize -AssignDriveLetter; ", disk.DiskNumber) +
                    "Wait-Vol $p2; " +
                    string.Format("Format-Volume -Partition $p2 -FileSystem NTFS -AllocationUnitSize 65536 -NewFileSystemLabel '{0}' -Confirm:$false | Out-Null; ", safeLabel) +
                    "Write-Output ('BOOT=' + $p1.DriveLetter + ':\\'); " +
                    "Write-Output ('DATA=' + $p2.DriveLetter + ':\\')";
            }
            else if (secureBoot)
            {
                long sizeMB = (disk.SizeBytes > 32L * 1024L * 1024L * 1024L) ? 32000 : 0;
                string sizeClause = sizeMB > 0 ? string.Format("-Size {0}MB", sizeMB) : "-UseMaximumSize";
                psCmd =
                    "$ErrorActionPreference = 'Stop'; " + waitVolFunc +
                    string.Format("$p1 = New-Partition -DiskNumber {0} {1} -AssignDriveLetter; ", disk.DiskNumber, sizeClause) +
                    "Wait-Vol $p1; " +
                    string.Format("Format-Volume -Partition $p1 -FileSystem FAT32 -AllocationUnitSize 16384 -NewFileSystemLabel '{0}' -Confirm:$false | Out-Null; ", safeLabel) +
                    "Write-Output ('BOOT=' + $p1.DriveLetter + ':\\')";
            }
            else
            {
                psCmd =
                    "$ErrorActionPreference = 'Stop'; " + waitVolFunc +
                    string.Format("$p1 = New-Partition -DiskNumber {0} -UseMaximumSize -IsActive -AssignDriveLetter; ", disk.DiskNumber) +
                    "Wait-Vol $p1; " +
                    string.Format("Format-Volume -Partition $p1 -FileSystem NTFS -AllocationUnitSize 65536 -NewFileSystemLabel '{0}' -Confirm:$false | Out-Null; ", safeLabel) +
                    "Write-Output ('BOOT=' + $p1.DriveLetter + ':\\')";
            }

            var psRes = await ProcessRunner.RunAsync("powershell.exe",
                "-NoProfile -Command \"" + psCmd.Replace("\"", "\\\"") + "\"",
                delegate(string l) { logger.Log(l); }, ct);
            if (psRes.ExitCode != 0)
            {
                throw new Exception("USB partition/format failed with exit code " + psRes.ExitCode + ".");
            }

            string bootRoot = null;
            string dataRoot = null;
            foreach (string line in psRes.Lines)
            {
                string trimmed = (line ?? "").Trim();
                if (trimmed.StartsWith("BOOT=", StringComparison.OrdinalIgnoreCase)) { bootRoot = trimmed.Substring(5); }
                else if (trimmed.StartsWith("DATA=", StringComparison.OrdinalIgnoreCase)) { dataRoot = trimmed.Substring(5); }
            }

            if (string.IsNullOrEmpty(bootRoot) || (dualPartition && string.IsNullOrEmpty(dataRoot)))
            {
                List<string> roots = await WaitForDiskDriveLettersAsync(disk.DiskNumber, dualPartition ? 2 : 1, ct);
                var fallbackLayout = IdentifyPartitions(roots, dualPartition);
                if (string.IsNullOrEmpty(bootRoot)) { bootRoot = fallbackLayout.BootRoot; }
                if (string.IsNullOrEmpty(dataRoot)) { dataRoot = fallbackLayout.DataRoot; }
            }

            if (string.IsNullOrEmpty(bootRoot) || (dualPartition && string.IsNullOrEmpty(dataRoot)))
            {
                throw new Exception("USB formatted, but Windows did not assign drive letters cleanly.");
            }

            var layout = new FormattedUsbLayout { BootRoot = bootRoot, DataRoot = dataRoot, IsDualPartition = dualPartition };
            logger.Log(dualPartition
                ? string.Format("[OK] Fast formatted Disk {0} GPT Dual-Partition: Boot(FAT32 16K)={1}, Data(NTFS 64K)={2}", disk.DiskNumber, layout.BootRoot, layout.DataRoot)
                : string.Format("[OK] Fast formatted Disk {0} ({1}): {2}", disk.DiskNumber, secureBoot ? "GPT FAT32 16K" : "MBR NTFS 64K", layout.BootRoot));
            return layout;
        }

        private static async Task<FormattedUsbLayout> ResolveExistingLayoutAsync(UsbDiskInfo disk, bool preferDual, DeployLogger logger, CancellationToken ct)
        {
            List<string> roots = await WaitForDiskDriveLettersAsync(disk.DiskNumber, 1, ct);
            if (roots.Count == 0)
            {
                throw new Exception("No mounted drive letters found on selected USB disk.");
            }
            var layout = IdentifyPartitions(roots, preferDual && roots.Count >= 2);
            if (layout.IsDualPartition)
            {
                logger.Log(string.Format("[OK] Reusing Dual-Partition layout: Boot={0}, Data={1}", layout.BootRoot, layout.DataRoot));
            }
            else
            {
                string usbSources = Path.Combine(layout.BootRoot, "sources");
                if (Directory.Exists(usbSources))
                {
                    foreach (string oldFile in Directory.GetFiles(usbSources, "install*.*"))
                    {
                        if (oldFile.EndsWith(".wim", StringComparison.OrdinalIgnoreCase) ||
                            oldFile.EndsWith(".swm", StringComparison.OrdinalIgnoreCase) ||
                            oldFile.EndsWith(".esd", StringComparison.OrdinalIgnoreCase))
                        {
                            File.Delete(oldFile);
                        }
                    }
                }
                logger.Log("[OK] Reusing existing volume " + layout.BootRoot);
            }
            return layout;
        }

        private static FormattedUsbLayout IdentifyPartitions(List<string> roots, bool expectDual)
        {
            if (expectDual && roots.Count >= 2)
            {
                string fatRoot = null;
                string ntfsRoot = null;
                foreach (string r in roots)
                {
                    try
                    {
                        var di = new DriveInfo(r);
                        if (string.Equals(di.DriveFormat, "FAT32", StringComparison.OrdinalIgnoreCase) && fatRoot == null)
                        {
                            fatRoot = r;
                        }
                        else if (string.Equals(di.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase) && ntfsRoot == null)
                        {
                            ntfsRoot = r;
                        }
                    }
                    catch { }
                }
                if (fatRoot != null && ntfsRoot != null)
                {
                    return new FormattedUsbLayout { BootRoot = fatRoot, DataRoot = ntfsRoot, IsDualPartition = true };
                }
            }
            return new FormattedUsbLayout { BootRoot = roots[0], DataRoot = null, IsDualPartition = false };
        }

        private static async Task<List<string>> WaitForDiskDriveLettersAsync(int diskNumber, int expectedCount, CancellationToken ct)
        {
            for (int attempt = 0; attempt < 50; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                var roots = QueryDiskDriveRootsWmi(diskNumber);
                if (roots.Count >= expectedCount)
                {
                    bool allReady = true;
                    foreach (string r in roots)
                    {
                        try { if (!new DriveInfo(r).IsReady) { allReady = false; break; } }
                        catch { allReady = false; break; }
                    }
                    if (allReady) { return roots; }
                }
                await Task.Delay(100, ct);
            }
            return QueryDiskDriveRootsWmi(diskNumber);
        }

        private static List<string> QueryDiskDriveRootsWmi(int diskNumber)
        {
            var result = new List<string>();
            try
            {
                string partQuery = string.Format("ASSOCIATORS OF {{Win32_DiskDrive.DeviceID='\\\\.\\PHYSICALDRIVE{0}'}} WHERE AssocClass=Win32_DiskDriveToDiskPartition", diskNumber);
                using (var partSearcher = new ManagementObjectSearcher(partQuery))
                {
                    foreach (ManagementObject part in partSearcher.Get())
                    {
                        string partId = Convert.ToString(part["DeviceID"]);
                        string ldQuery = string.Format("ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{0}'}} WHERE AssocClass=Win32_LogicalDiskToPartition",
                            partId.Replace("'", "\\'"));
                        using (var ldSearcher = new ManagementObjectSearcher(ldQuery))
                        {
                            foreach (ManagementObject ld in ldSearcher.Get())
                            {
                                string dev = Convert.ToString(ld["DeviceID"]);
                                if (!string.IsNullOrEmpty(dev))
                                {
                                    string root = dev.TrimEnd('\\') + "\\";
                                    if (!result.Contains(root)) { result.Add(root); }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        private static async Task<string> MountIsoAsync(string isoPath, DeployLogger logger, CancellationToken ct)
        {
            string cmd = string.Format(
                "$m = Mount-DiskImage -ImagePath '{0}' -PassThru -ErrorAction Stop; " +
                "$v = $m | Get-Volume; Write-Output ($v.DriveLetter + ':\\')",
                isoPath.Replace("'", "''"));
            var res = await ProcessRunner.RunAsync("powershell.exe",
                "-NoProfile -Command \"" + cmd.Replace("\"", "\\\"") + "\"",
                null, ct);
            if (res.ExitCode != 0 || res.Lines.Count == 0)
            {
                throw new Exception("Failed to mount ISO: " + isoPath);
            }
            string drive = res.Lines[res.Lines.Count - 1].Trim();
            logger.Log("[OK] Mounted ISO at " + drive);
            return drive;
        }
    }
}

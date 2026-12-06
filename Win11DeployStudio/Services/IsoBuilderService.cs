using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.Win32;
using Win11DeployStudio.Models;

namespace Win11DeployStudio.Services
{
    public class ValidationReport
    {
        public bool Passed { get; set; }
        public string IsoPath { get; set; }
        public double IsoSizeGB { get; set; }
        public string Sha256 { get; set; }
        public int InstallThirdPartyDrivers { get; set; }
        public int BootThirdPartyDrivers { get; set; }
        public bool ChromeDefaultVerified { get; set; }
        public bool SetupCompleteVerified { get; set; }
        public bool AutounattendVerified { get; set; }
        public string Summary { get; set; }
    }

    public class IsoBuilderService
    {
        public static string FindOscdimg()
        {
            string[] candidates = new string[]
            {
                @"C:\Program Files (x86)\Windows Kits\10\Assessment and Deployment Kit\Deployment Tools\amd64\Oscdimg\oscdimg.exe",
                @"C:\Program Files\Windows Kits\10\Assessment and Deployment Kit\Deployment Tools\amd64\Oscdimg\oscdimg.exe"
            };
            foreach (string p in candidates)
            {
                if (File.Exists(p)) { return p; }
            }
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(dir)) { continue; }
                string full = Path.Combine(dir.Trim(), "oscdimg.exe");
                if (File.Exists(full)) { return full; }
            }
            return null;
        }

        public static string GetHostEditionName()
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Caption FROM Win32_OperatingSystem"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        object cap = obj["Caption"];
                        if (cap != null)
                        {
                            string s = cap.ToString().Trim();
                            if (s.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase))
                            {
                                s = s.Substring("Microsoft ".Length).Trim();
                            }
                            return s;
                        }
                    }
                }
            }
            catch { }
            return "Windows 11 Home";
        }

        public async Task<bool> InstallAdkAsync(DeployLogger logger, CancellationToken ct)
        {
            logger.Log("[INFO] Installing Microsoft.WindowsADK via winget...");
            var res = await ProcessRunner.RunAsync(
                "winget.exe",
                "install --id Microsoft.WindowsADK --exact --accept-package-agreements --accept-source-agreements",
                delegate(string line) { logger.Log(line); },
                ct);
            if (res.ExitCode != 0)
            {
                logger.Log(string.Format("[ERROR] winget exited with code {0}.", res.ExitCode));
                return false;
            }
            string found = FindOscdimg();
            logger.Log(found != null ? "[OK] oscdimg.exe located: " + found : "[WARN] ADK installed, but oscdimg.exe not found in default paths.");
            return found != null;
        }

        public async Task DownloadIsoAsync(string url, string destinationPath, string expectedSha256, DeployLogger logger, CancellationToken ct)
        {
            string dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            logger.Log(string.Format("[INFO] Downloading ISO from {0} -> {1}", url, destinationPath));
            string args = string.Format("--fail --location --connect-timeout 25 --speed-time 30 --speed-limit 1024 --retry 3 -o \"{0}\" \"{1}\"", destinationPath, url);
            var res = await ProcessRunner.RunAsync("curl.exe", args, delegate(string l) { logger.Log(l); }, ct);
            if (res.ExitCode != 0)
            {
                throw new Exception(string.Format("curl.exe failed downloading ISO (exit code {0}).", res.ExitCode));
            }
            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                logger.Log("[INFO] Verifying SHA-256 checksum...");
                string actual = await Task.Run(delegate { return ComputeSha256(destinationPath); }, ct);
                if (!string.Equals(actual.Trim(), expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new Exception(string.Format("SHA-256 mismatch! Expected: {0} | Actual: {1}", expectedSha256, actual));
                }
                logger.Log("[OK] SHA-256 verified: " + actual);
            }
            logger.Log("[OK] ISO download complete: " + destinationPath);
        }

        public async Task<List<EditionInfo>> InspectIsoEditionsAsync(string isoPath, DeployLogger logger, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(isoPath) || !File.Exists(isoPath))
            {
                throw new FileNotFoundException("Source ISO not found.", isoPath);
            }

            string hostEdition = GetHostEditionName();
            string driveRoot = null;
            try
            {
                driveRoot = await MountIsoAsync(isoPath, logger, ct);
                string wimPath = Path.Combine(driveRoot, "sources", "install.wim");
                string esdPath = Path.Combine(driveRoot, "sources", "install.esd");
                string imageFile = File.Exists(wimPath) ? wimPath : (File.Exists(esdPath) ? esdPath : null);
                if (imageFile == null)
                {
                    throw new Exception("Neither sources\\install.wim nor sources\\install.esd found in ISO.");
                }

                logger.Log("[INFO] Reading editions from " + imageFile + " ...");
                var res = await ProcessRunner.RunAsync(
                    "dism.exe",
                    string.Format("/Get-WimInfo /WimFile:\"{0}\"", imageFile),
                    null,
                    ct);
                if (res.ExitCode != 0)
                {
                    throw new Exception(string.Format("dism /Get-WimInfo failed (exit code {0}).", res.ExitCode));
                }

                var list = ParseWimInfo(res.Lines, hostEdition);
                logger.Log(string.Format("[OK] Found {0} Windows edition(s) in ISO (Host edition: {1}).", list.Count, hostEdition));
                return list;
            }
            finally
            {
                if (!string.IsNullOrEmpty(isoPath))
                {
                    DismountIsoSync(isoPath, logger);
                }
            }
        }

        public async Task<ValidationReport> BuildIsoAsync(
            IsoBuildConfig config,
            DeployLogger logger,
            Action<ProgressState> onProgress,
            CancellationToken ct)
        {
            if (config == null) { throw new ArgumentNullException("config"); }
            if (!File.Exists(config.SourceIsoPath)) { throw new FileNotFoundException("Source ISO not found.", config.SourceIsoPath); }

            string oscdimg = FindOscdimg();
            if (oscdimg == null)
            {
                throw new Exception("oscdimg.exe not found. Click 'Install ADK' in the header or install Windows ADK Deployment Tools.");
            }

            string workRoot = Path.Combine(Path.GetDirectoryName(config.OutputIsoPath) ?? Environment.CurrentDirectory, "Work");
            string isoExtracted = Path.Combine(workRoot, "ISO_Extracted");
            string mountInstall = Path.Combine(workRoot, "Mount_Install");
            string mountBoot = Path.Combine(workRoot, "Mount_Boot");
            string driversWork = Path.Combine(workRoot, "Drivers");
            string appsWork = Path.Combine(workRoot, "Apps");
            string buildLogPath = Path.Combine(workRoot, "build.log");

            var sw = Stopwatch.StartNew();
            int totalSteps = 12;

            Action<int, string> report = delegate(int stepNum, string title)
            {
                int remaining = totalSteps - stepNum;
                int pct = (int)Math.Floor(((double)(stepNum - 1) / totalSteps) * 100.0);
                logger.Log(string.Format("=== [Step {0}/{1} | Remaining: {2} | Elapsed: {3}] {4} ===",
                    stepNum, totalSteps, remaining, sw.Elapsed.ToString(@"hh\:mm\:ss"), title));
                if (onProgress != null)
                {
                    onProgress(new ProgressState
                    {
                        CurrentStep = stepNum,
                        TotalSteps = totalSteps,
                        RemainingSteps = remaining,
                        Title = title,
                        PercentComplete = pct,
                        Elapsed = sw.Elapsed
                    });
                }
            };

            // Prepare clean Work directories before opening build.log
            await CleanupSafetyAsync(mountInstall, mountBoot, logger);
            foreach (string sub in new string[] { isoExtracted, mountInstall, mountBoot, driversWork, appsWork })
            {
                if (Directory.Exists(sub)) { Directory.Delete(sub, true); }
                Directory.CreateDirectory(sub);
            }
            logger.SetLogFile(buildLogPath, true);

            bool buildCompleted = false;
            try
            {
                // Step 1
                report(1, "Verify Windows ADK & workspace");
                logger.Log("[OK] oscdimg.exe: " + oscdimg);
                logger.Log("[OK] Source ISO : " + config.SourceIsoPath);
                logger.Log("[OK] Output ISO : " + config.OutputIsoPath);

                // Step 2
                report(2, "Extract source Windows 11 ISO");
                string mountedDrive = null;
                try
                {
                    mountedDrive = await MountIsoAsync(config.SourceIsoPath, logger, ct);
                    logger.Log("[INFO] Copying ISO contents from " + mountedDrive + " to " + isoExtracted + " ...");
                    var copyRes = await ProcessRunner.RunAsync(
                        "robocopy.exe",
                        string.Format("\"{0}\" \"{1}\" /E /NFL /NDL /NJH /NJS /NC /NS /NP", SafeRoboDir(mountedDrive), SafeRoboDir(isoExtracted)),
                        delegate(string l) { logger.Log(l); },
                        ct);
                    if (copyRes.ExitCode >= 8)
                    {
                        throw new Exception("robocopy failed copying source ISO (exit code " + copyRes.ExitCode + ").");
                    }
                }
                finally
                {
                    DismountIsoSync(config.SourceIsoPath, logger);
                }
                await ProcessRunner.RunAsync("attrib.exe", string.Format("-R \"{0}\"", isoExtracted), null, ct);
                await ProcessRunner.RunAsync("attrib.exe", string.Format("-R \"{0}\\*.*\" /S /D", isoExtracted), null, ct);
                logger.Log("[OK] Source ISO extracted and read-only attributes cleared.");

                // Step 3
                report(3, "Prepare install.wim & export target Windows edition");
                string sourcesDir = Path.Combine(isoExtracted, "sources");
                string wimPath = Path.Combine(sourcesDir, "install.wim");
                string esdPath = Path.Combine(sourcesDir, "install.esd");
                string sourceImg = File.Exists(wimPath) ? wimPath : (File.Exists(esdPath) ? esdPath : null);
                if (sourceImg == null) { throw new Exception("No install.wim or install.esd found in extracted ISO."); }

                int mountIndex = 1;
                if (config.ExportSingleEdition || sourceImg.EndsWith(".esd", StringComparison.OrdinalIgnoreCase))
                {
                    int idx = config.TargetEditionIndex > 0 ? config.TargetEditionIndex : 1;
                    string exportedWim = Path.Combine(workRoot, "install_single.wim");
                    if (File.Exists(exportedWim)) { File.Delete(exportedWim); }
                    logger.Log(string.Format("[INFO] Exporting Index {0} ({1}) with /Compress:max...", idx, config.TargetEditionName ?? "Selected Edition"));
                    await RunDismAsync(string.Format("/Export-Image /SourceImageFile:\"{0}\" /SourceIndex:{1} /DestinationImageFile:\"{2}\" /Compress:max",
                        sourceImg, idx, exportedWim), logger, ct);
                    if (File.Exists(esdPath)) { File.Delete(esdPath); }
                    if (File.Exists(wimPath)) { File.Delete(wimPath); }
                    File.Move(exportedWim, wimPath);
                    mountIndex = 1;
                    logger.Log("[OK] Exported single-edition install.wim (Index 1).");
                }
                else
                {
                    mountIndex = config.TargetEditionIndex > 0 ? config.TargetEditionIndex : 1;
                    logger.Log(string.Format("[INFO] Keeping all editions; targeting Index {0}.", mountIndex));
                }

                // Step 4
                report(4, "Extract & sanitize driver package");
                string driversPayload = null;
                string acerAppsSource = null;
                if (!string.IsNullOrWhiteSpace(config.DriverSourcePath))
                {
                    if (File.Exists(config.DriverSourcePath) && config.DriverSourcePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        logger.Log("[INFO] Extracting driver archive: " + config.DriverSourcePath);
                        await Task.Run(delegate { ZipFile.ExtractToDirectory(config.DriverSourcePath, driversWork); }, ct);
                        // Recursively unpack any nested .zip archives
                        string[] nestedZips = Directory.GetFiles(driversWork, "*.zip", SearchOption.AllDirectories);
                        foreach (string nz in nestedZips)
                        {
                            string dest = Path.Combine(Path.GetDirectoryName(nz), Path.GetFileNameWithoutExtension(nz));
                            logger.Log("[INFO] Unpacking nested archive: " + nz);
                            ZipFile.ExtractToDirectory(nz, dest);
                        }
                    }
                    else if (Directory.Exists(config.DriverSourcePath))
                    {
                        logger.Log("[INFO] Copying driver folder: " + config.DriverSourcePath);
                        await ProcessRunner.RunAsync("robocopy.exe",
                            string.Format("\"{0}\" \"{1}\" /E /NFL /NDL /NJH /NJS /NC /NS /NP", SafeRoboDir(config.DriverSourcePath), SafeRoboDir(driversWork)),
                            null, ct);
                    }

                    string candidateDrivers = LocateDriversRoot(driversWork);
                    if (candidateDrivers != null)
                    {
                        driversPayload = candidateDrivers;
                        string parent = Directory.GetParent(candidateDrivers).FullName;
                        string appCandidate = Path.Combine(parent, "APP");
                        if (Directory.Exists(appCandidate)) { acerAppsSource = appCandidate; }
                    }
                    else
                    {
                        driversPayload = driversWork;
                    }

                    if (config.ExcludeCodecUninstall)
                    {
                        string oldCodec = Path.Combine(driversPayload, "Codec", "1---uninstall(1.7.4)");
                        if (Directory.Exists(oldCodec))
                        {
                            Directory.Delete(oldCodec, true);
                            logger.Log("[OK] Excluded obsolete Codec folder: 1---uninstall(1.7.4)");
                        }
                        string codecRoot = Path.Combine(driversPayload, "Codec");
                        if (Directory.Exists(codecRoot))
                        {
                            foreach (string d in Directory.GetDirectories(codecRoot, "2---install*"))
                            {
                                string clean = Path.Combine(codecRoot, "2---install_1.7.21.5");
                                if (!string.Equals(d, clean, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(clean))
                                {
                                    Directory.Move(d, clean);
                                    logger.Log("[OK] Normalized Codec folder name to 2---install_1.7.21.5");
                                }
                            }
                        }
                    }

                    int infCount = Directory.GetFiles(driversPayload, "*.inf", SearchOption.AllDirectories).Length;
                    logger.Log(string.Format("[OK] Prepared drivers payload ({0} .inf files): {1}", infCount, driversPayload));
                }
                else
                {
                    logger.Log("[INFO] No driver package specified; skipping driver extraction.");
                }

                // Step 5
                report(5, "Mount install.wim & inject hardware drivers + companion UWP");
                await RunDismAsync(string.Format("/Mount-Wim /WimFile:\"{0}\" /Index:{1} /MountDir:\"{2}\"", wimPath, mountIndex, mountInstall), logger, ct);

                if (config.InjectInstallWimDrivers && !string.IsNullOrEmpty(driversPayload))
                {
                    string[] subdirs = Directory.GetDirectories(driversPayload);
                    if (subdirs.Length > 0)
                    {
                        Array.Sort(subdirs);
                        foreach (string sub in subdirs)
                        {
                            ct.ThrowIfCancellationRequested();
                            logger.Log("[INFO] Injecting driver subsystem: " + Path.GetFileName(sub));
                            var drvRes = await ProcessRunner.RunAsync(
                                "dism.exe",
                                string.Format("/Image:\"{0}\" /Add-Driver /Driver:\"{1}\" /Recurse", mountInstall, sub),
                                delegate(string l) { logger.Log(l); },
                                ct);
                            if (drvRes.ExitCode != 0)
                            {
                                logger.Log(string.Format("[WARN] dism /Add-Driver for {0} returned exit code {1} (continuing).", Path.GetFileName(sub), drvRes.ExitCode));
                            }
                        }
                    }
                    else
                    {
                        await RunDismAsync(string.Format("/Image:\"{0}\" /Add-Driver /Driver:\"{1}\" /Recurse", mountInstall, driversPayload), logger, ct);
                    }
                }

                if (config.ProvisionDriverUwp && !string.IsNullOrEmpty(driversPayload))
                {
                    string[] appxFiles = Directory.GetFiles(driversPayload, "*.appx", SearchOption.AllDirectories);
                    foreach (string appx in appxFiles)
                    {
                        string dir = Path.GetDirectoryName(appx);
                        string[] licenses = Directory.GetFiles(dir, "*License*.xml");
                        if (licenses.Length > 0)
                        {
                            logger.Log("[INFO] Provisioning UWP package: " + Path.GetFileName(appx));
                            await RunDismAsync(string.Format("/Image:\"{0}\" /Add-ProvisionedAppxPackage /PackagePath:\"{1}\" /LicensePath:\"{2}\" /Region=\"all\"",
                                mountInstall, appx, licenses[0]), logger, ct);
                        }
                    }
                }

                // Step 6
                report(6, "Remove selected Windows bloatware Appx packages & capabilities");
                await RemoveBloatwareAsync(mountInstall, config, logger, ct);

                // Step 7
                report(7, "Configure offline settings, Edge policies & Chrome default browser");
                await ApplyOfflineRegistrySettingsAsync(mountInstall, config, logger, ct);

                if (config.RemoveEdge)
                {
                    await RemoveOfflineEdgeStubsAsync(mountInstall, logger, ct);
                }

                if (config.SetChromeDefault)
                {
                    string chromeAssocPath = Path.Combine(appsWork, "ChromeAssociations.xml");
                    File.WriteAllText(chromeAssocPath, BuildChromeAssociationsXml(), new UTF8Encoding(false));
                    await RunDismAsync(string.Format("/Image:\"{0}\" /Import-DefaultAppAssociations:\"{1}\"", mountInstall, chromeAssocPath), logger, ct);
                    logger.Log("[OK] Imported ChromeAssociations.xml into OEMDefaultAssociations.xml.");
                }

                // Step 8
                report(8, "Stage Office, Chrome, local apps, Acer utilities, SetupComplete.cmd & autounattend.xml");
                StageSoftwareAndScripts(isoExtracted, mountInstall, appsWork, acerAppsSource, config, logger);

                // Step 9
                report(9, "Mount boot.wim (Index 2) & inject boot-critical drivers");
                string bootWimPath = Path.Combine(sourcesDir, "boot.wim");
                await RunDismAsync(string.Format("/Mount-Wim /WimFile:\"{0}\" /Index:2 /MountDir:\"{1}\"", bootWimPath, mountBoot), logger, ct);

                if (config.InjectBootWimDrivers && !string.IsNullOrEmpty(driversPayload))
                {
                    string[] bootNames = new string[] { "BKC", "Storage", "IRST", "VMD", "WIFI", "LAN", "TF" };
                    bool anyMatched = false;
                    foreach (string bn in bootNames)
                    {
                        string sub = Path.Combine(driversPayload, bn);
                        if (Directory.Exists(sub))
                        {
                            anyMatched = true;
                            logger.Log("[INFO] Injecting boot-critical drivers (" + bn + ") into boot.wim...");
                            var bRes = await ProcessRunner.RunAsync("dism.exe",
                                string.Format("/Image:\"{0}\" /Add-Driver /Driver:\"{1}\" /Recurse", mountBoot, sub),
                                delegate(string l) { logger.Log(l); }, ct);
                            if (bRes.ExitCode != 0)
                            {
                                logger.Log(string.Format("[WARN] boot.wim driver injection ({0}) returned exit code {1}.", bn, bRes.ExitCode));
                            }
                        }
                    }
                    if (!anyMatched)
                    {
                        logger.Log("[INFO] Injecting driver folder into boot.wim...");
                        await ProcessRunner.RunAsync("dism.exe",
                            string.Format("/Image:\"{0}\" /Add-Driver /Driver:\"{1}\" /Recurse", mountBoot, driversPayload),
                            delegate(string l) { logger.Log(l); }, ct);
                    }
                }

                if (config.BypassTpmAndRam)
                {
                    await ApplyBootLabConfigBypassAsync(mountBoot, logger, ct);
                }

                // Step 10
                report(10, "Commit boot.wim & install.wim and rebuild bootable ISO");
                await RunDismAsync(string.Format("/Unmount-Wim /MountDir:\"{0}\" /Commit", mountBoot), logger, ct);
                await RunDismAsync(string.Format("/Unmount-Wim /MountDir:\"{0}\" /Commit", mountInstall), logger, ct);
                await RunDismAsync("/Cleanup-Mountpoints", logger, ct);

                // Step 11
                report(11, "Build dual-bootable ISO via oscdimg.exe");
                if (File.Exists(config.OutputIsoPath)) { File.Delete(config.OutputIsoPath); }
                string etfs = Path.Combine(isoExtracted, "boot", "etfsboot.com");
                string efi = Path.Combine(isoExtracted, "efi", "microsoft", "boot", "efisys.bin");
                string oscArgs = string.Format("-m -o -u2 -udfver102 -bootdata:2#p0,e,b\"{0}\"#pEF,e,b\"{1}\" \"{2}\" \"{3}\"",
                    etfs, efi, isoExtracted, config.OutputIsoPath);
                var oscRes = await ProcessRunner.RunAsync(oscdimg, oscArgs, delegate(string l) { logger.Log(l); }, ct);
                if (oscRes.ExitCode != 0)
                {
                    throw new Exception("oscdimg.exe failed with exit code " + oscRes.ExitCode + ".");
                }
                logger.Log("[OK] Rebuilt bootable ISO: " + config.OutputIsoPath);

                // Step 12
                report(12, "Validate output ISO & clean up temporary Work folders");
                ValidationReport valReport = await ValidateIsoInternalAsync(config.OutputIsoPath, mountInstall, mountBoot, logger, ct);

                if (config.CleanupWorkAfterBuild)
                {
                    foreach (string sub in new string[] { isoExtracted, mountInstall, mountBoot, driversWork, appsWork })
                    {
                        if (Directory.Exists(sub))
                        {
                            Directory.Delete(sub, true);
                            logger.Log("[OK] Cleaned up: " + sub);
                        }
                    }
                }

                buildCompleted = true;
                sw.Stop();
                if (onProgress != null)
                {
                    onProgress(new ProgressState
                    {
                        CurrentStep = totalSteps,
                        TotalSteps = totalSteps,
                        RemainingSteps = 0,
                        Title = "Completed",
                        PercentComplete = 100,
                        Elapsed = sw.Elapsed
                    });
                }
                logger.Log(string.Format("=== BUILD & VALIDATION COMPLETED in {0} ===", sw.Elapsed.ToString(@"hh\:mm\:ss")));
                return valReport;
            }
            finally
            {
                if (!buildCompleted)
                {
                    CleanupSafetySync(mountInstall, mountBoot, logger);
                }
            }
        }

        public async Task<ValidationReport> ValidateIsoAsync(
            string isoPath,
            DeployLogger logger,
            Action<ProgressState> onProgress,
            CancellationToken ct)
        {
            string baseDir = Path.GetDirectoryName(isoPath) ?? Environment.CurrentDirectory;
            string tmpRoot = Path.Combine(baseDir, "Work", "_VerifyTemp");
            string mInstall = Path.Combine(tmpRoot, "Mount_Install");
            string mBoot = Path.Combine(tmpRoot, "Mount_Boot");
            Directory.CreateDirectory(mInstall);
            Directory.CreateDirectory(mBoot);

            var sw = Stopwatch.StartNew();
            if (onProgress != null)
            {
                onProgress(new ProgressState { CurrentStep = 1, TotalSteps = 3, RemainingSteps = 2, Title = "Checking ISO boot files & SHA-256", PercentComplete = 15, Elapsed = sw.Elapsed });
            }

            try
            {
                return await ValidateIsoInternalAsync(isoPath, mInstall, mBoot, logger, ct);
            }
            finally
            {
                CleanupSafetySync(mInstall, mBoot, logger);
                try { if (Directory.Exists(tmpRoot)) { Directory.Delete(tmpRoot, true); } } catch { }
                if (onProgress != null)
                {
                    onProgress(new ProgressState { CurrentStep = 3, TotalSteps = 3, RemainingSteps = 0, Title = "Validation Complete", PercentComplete = 100, Elapsed = sw.Elapsed });
                }
            }
        }

        private async Task<ValidationReport> ValidateIsoInternalAsync(
            string isoPath,
            string mountInstall,
            string mountBoot,
            DeployLogger logger,
            CancellationToken ct)
        {
            if (!File.Exists(isoPath)) { throw new FileNotFoundException("Output ISO not found.", isoPath); }
            var report = new ValidationReport();
            report.IsoPath = isoPath;
            FileInfo fi = new FileInfo(isoPath);
            report.IsoSizeGB = Math.Round((double)fi.Length / (1024.0 * 1024.0 * 1024.0), 2);
            if (fi.Length <= 0) { throw new Exception("Output ISO is 0 bytes."); }

            logger.Log(string.Format("[Verify] Computing SHA-256 for {0} ({1:F2} GB)...", fi.Name, report.IsoSizeGB));
            report.Sha256 = await Task.Run(delegate { return ComputeSha256(isoPath); }, ct);
            logger.Log("[Verify] SHA-256: " + report.Sha256);

            string isoDrive = null;
            try
            {
                isoDrive = await MountIsoAsync(isoPath, logger, ct);
                string[] isoMust = new string[]
                {
                    @"efi\microsoft\boot\efisys.bin",
                    @"efi\boot\bootx64.efi",
                    @"boot\etfsboot.com",
                    @"sources\boot.wim",
                    @"sources\install.wim"
                };
                foreach (string rel in isoMust)
                {
                    string p = Path.Combine(isoDrive, rel);
                    if (!File.Exists(p))
                    {
                        throw new Exception("ISO verification failed — missing: " + rel);
                    }
                    logger.Log("[Verify] OK in ISO: \\" + rel);
                }

                string autounattend = Path.Combine(isoDrive, "autounattend.xml");
                if (File.Exists(autounattend))
                {
                    ValidateXmlFile(autounattend);
                    report.AutounattendVerified = true;
                    logger.Log("[Verify] autounattend.xml XML syntax valid.");
                }

                string wim = Path.Combine(isoDrive, "sources", "install.wim");
                string boot = Path.Combine(isoDrive, "sources", "boot.wim");

                await RunDismAsync(string.Format("/Mount-Wim /WimFile:\"{0}\" /Index:1 /MountDir:\"{1}\" /ReadOnly", wim, mountInstall), logger, ct);
                await RunDismAsync(string.Format("/Mount-Wim /WimFile:\"{0}\" /Index:2 /MountDir:\"{1}\" /ReadOnly", boot, mountBoot), logger, ct);

                var instDrv = await ProcessRunner.RunAsync("dism.exe", string.Format("/Image:\"{0}\" /Get-Drivers", mountInstall), null, ct);
                report.InstallThirdPartyDrivers = CountMatches(instDrv.Lines, @"Published Name\s*:\s*oem\d+\.inf");
                logger.Log(string.Format("[Verify] install.wim third-party OEM drivers: {0}", report.InstallThirdPartyDrivers));

                var bootDrv = await ProcessRunner.RunAsync("dism.exe", string.Format("/Image:\"{0}\" /Get-Drivers", mountBoot), null, ct);
                report.BootThirdPartyDrivers = CountMatches(bootDrv.Lines, @"Published Name\s*:\s*oem\d+\.inf");
                logger.Log(string.Format("[Verify] boot.wim (Index 2) third-party OEM drivers: {0}", report.BootThirdPartyDrivers));

                string scPath = Path.Combine(mountInstall, @"Windows\Setup\Scripts\SetupComplete.cmd");
                report.SetupCompleteVerified = File.Exists(scPath);
                logger.Log(report.SetupCompleteVerified ? "[Verify] SetupComplete.cmd present." : "[Verify] SetupComplete.cmd not present.");

                string oemAssoc = Path.Combine(mountInstall, @"Windows\System32\OEMDefaultAssociations.xml");
                if (File.Exists(oemAssoc))
                {
                    ValidateXmlFile(oemAssoc);
                    string txt = File.ReadAllText(oemAssoc);
                    report.ChromeDefaultVerified = txt.IndexOf("ChromeHTML", StringComparison.OrdinalIgnoreCase) >= 0;
                    logger.Log(report.ChromeDefaultVerified ? "[Verify] OEMDefaultAssociations.xml references ChromeHTML." : "[Verify] OEMDefaultAssociations.xml does not reference ChromeHTML.");
                }
            }
            finally
            {
                CleanupSafetySync(mountInstall, mountBoot, logger);
                DismountIsoSync(isoPath, logger);
            }

            report.Passed = true;
            report.Summary = string.Format("PASS | {0:F2} GB | install.wim drivers: {1} | boot.wim drivers: {2} | SHA256: {3}",
                report.IsoSizeGB, report.InstallThirdPartyDrivers, report.BootThirdPartyDrivers, report.Sha256);
            logger.Log("[Verify] " + report.Summary);
            return report;
        }

        private static async Task RemoveBloatwareAsync(string mountInstall, IsoBuildConfig config, DeployLogger logger, CancellationToken ct)
        {
            if (config.DebloatPackageNames != null && config.DebloatPackageNames.Count > 0)
            {
                var pkgRes = await ProcessRunner.RunAsync("dism.exe",
                    string.Format("/Image:\"{0}\" /Get-ProvisionedAppxPackages", mountInstall), null, ct);

                var targets = new List<string>();
                string curDisplay = null;
                foreach (string line in pkgRes.Lines)
                {
                    Match dm = Regex.Match(line, @"^\s*DisplayName\s*:\s*(.+)$");
                    if (dm.Success)
                    {
                        curDisplay = dm.Groups[1].Value.Trim();
                        continue;
                    }
                    Match pm = Regex.Match(line, @"^\s*PackageName\s*:\s*(.+)$");
                    if (pm.Success && curDisplay != null)
                    {
                        if (config.DebloatPackageNames.Contains(curDisplay))
                        {
                            targets.Add(pm.Groups[1].Value.Trim());
                        }
                        curDisplay = null;
                    }
                }

                logger.Log(string.Format("[INFO] Removing {0} selected bloatware Appx package(s)...", targets.Count));
                foreach (string pkgName in targets)
                {
                    ct.ThrowIfCancellationRequested();
                    var rm = await ProcessRunner.RunAsync("dism.exe",
                        string.Format("/Image:\"{0}\" /Remove-ProvisionedAppxPackage /PackageName:\"{1}\"", mountInstall, pkgName),
                        null, ct);
                    if (rm.ExitCode == 0)
                    {
                        logger.Log("[OK] Removed Appx: " + pkgName);
                    }
                    else
                    {
                        logger.Log(string.Format("[WARN] Skipped/protected Appx ({0}): exit {1}", pkgName, rm.ExitCode));
                    }
                }
            }

            if (config.DebloatCapabilityPatterns != null && config.DebloatCapabilityPatterns.Count > 0)
            {
                var capRes = await ProcessRunner.RunAsync("dism.exe",
                    string.Format("/Image:\"{0}\" /Get-Capabilities", mountInstall), null, ct);
                string curCap = null;
                foreach (string line in capRes.Lines)
                {
                    Match cm = Regex.Match(line, @"^\s*Capability Identity\s*:\s*(.+)$");
                    if (cm.Success)
                    {
                        curCap = cm.Groups[1].Value.Trim();
                        continue;
                    }
                    Match sm = Regex.Match(line, @"^\s*State\s*:\s*(.+)$");
                    if (sm.Success && curCap != null)
                    {
                        if (sm.Groups[1].Value.Trim().Equals("Installed", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (string pat in config.DebloatCapabilityPatterns)
                            {
                                string regexPat = "^" + Regex.Escape(pat).Replace("\\*", ".*") + "$";
                                if (Regex.IsMatch(curCap, regexPat, RegexOptions.IgnoreCase))
                                {
                                    logger.Log("[INFO] Removing capability: " + curCap);
                                    await ProcessRunner.RunAsync("dism.exe",
                                        string.Format("/Image:\"{0}\" /Remove-Capability /CapabilityName:\"{1}\"", mountInstall, curCap),
                                        null, ct);
                                    break;
                                }
                            }
                        }
                        curCap = null;
                    }
                }
            }
        }

        private static async Task RemoveOfflineEdgeStubsAsync(string mountInstall, DeployLogger logger, CancellationToken ct)
        {
            var pkgRes = await ProcessRunner.RunAsync("dism.exe",
                string.Format("/Image:\"{0}\" /Get-ProvisionedAppxPackages", mountInstall), null, ct);
            foreach (string line in pkgRes.Lines)
            {
                Match pm = Regex.Match(line, @"^\s*PackageName\s*:\s*(Microsoft\.MicrosoftEdge(\.Stable)?_.*)$");
                if (pm.Success)
                {
                    string pkgName = pm.Groups[1].Value.Trim();
                    logger.Log("[INFO] Removing provisioned Edge Appx: " + pkgName);
                    await ProcessRunner.RunAsync("dism.exe",
                        string.Format("/Image:\"{0}\" /Remove-ProvisionedAppxPackage /PackageName:\"{1}\"", mountInstall, pkgName),
                        null, ct);
                }
            }

            string[] shortcuts = new string[]
            {
                Path.Combine(mountInstall, @"Users\Default\Desktop\Microsoft Edge.lnk"),
                Path.Combine(mountInstall, @"Users\Public\Desktop\Microsoft Edge.lnk"),
                Path.Combine(mountInstall, @"ProgramData\Microsoft\Windows\Start Menu\Programs\Microsoft Edge.lnk")
            };
            foreach (string s in shortcuts)
            {
                if (File.Exists(s))
                {
                    File.Delete(s);
                    logger.Log("[OK] Deleted offline Edge shortcut: " + s);
                }
            }
        }

        private static async Task ApplyOfflineRegistrySettingsAsync(string mountInstall, IsoBuildConfig config, DeployLogger logger, CancellationToken ct)
        {
            string ntUserDat = Path.Combine(mountInstall, @"Users\Default\NTUSER.DAT");
            string defHive = @"HKLM\OFFLINE_DEFAULT_WIN11";
            await RunRegAsync(string.Format("load {0} \"{1}\"", defHive, ntUserDat), logger, ct);
            try
            {
                if (config.ConfigureDownloadsFolder && !string.IsNullOrWhiteSpace(config.DownloadsFolderPath))
                {
                    string dl = config.DownloadsFolderPath.Trim().TrimEnd('\\');
                    string guid = "{374DE290-123F-4565-9164-39C4925E467B}";
                    await RunRegAsync(string.Format("add \"{0}\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\User Shell Folders\" /v {1} /t REG_EXPAND_SZ /d \"{2}\" /f", defHive, guid, dl), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Shell Folders\" /v {1} /t REG_SZ /d \"{2}\" /f", defHive, guid, dl), logger, ct);
                    string root = Path.GetPathRoot(dl);
                    string ro = string.Format("cmd.exe /c if exist {0} if not exist \"{1}\" mkdir \"{1}\"", root, dl);
                    await RunRegAsync(string.Format("add \"{0}\\Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce\" /v EnsureDownloadsFolder /t REG_SZ /d \"{1}\" /f", defHive, ro.Replace("\"", "\\\"")), logger, ct);
                    logger.Log("[OK] Set Default User Downloads -> " + dl);
                }

                string adv = defHive + @"\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                if (config.ShowFileExtensionsAndHidden)
                {
                    await RunRegAsync(string.Format("add \"{0}\" /v HideFileExt /t REG_DWORD /d 0 /f", adv), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\" /v Hidden /t REG_DWORD /d 1 /f", adv), logger, ct);
                }
                if (config.EnableTaskbarEndTask)
                {
                    await RunRegAsync(string.Format("add \"{0}\\TaskbarDeveloperSettings\" /v TaskbarEndTask /t REG_DWORD /d 1 /f", adv), logger, ct);
                }
                if (config.EnableDarkMode)
                {
                    string pers = defHive + @"\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
                    await RunRegAsync(string.Format("add \"{0}\" /v AppsUseLightTheme /t REG_DWORD /d 0 /f", pers), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\" /v SystemUsesLightTheme /t REG_DWORD /d 0 /f", pers), logger, ct);
                }
                if (config.SuppressConsumerBloat)
                {
                    await TryRunRegAsync(string.Format("add \"{0}\" /v TaskbarDa /t REG_DWORD /d 0 /f", adv), "TaskbarDa", logger, ct);
                    await TryRunRegAsync(string.Format("add \"{0}\\Software\\Microsoft\\Windows\\CurrentVersion\\SearchSettings\" /v IsDynamicSearchBoxEnabled /t REG_DWORD /d 0 /f", defHive), "IsDynamicSearchBoxEnabled", logger, ct);
                    string cdm = defHive + @"\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
                    foreach (string valName in new string[] {
                        "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled",
                        "SubscribedContent-353698Enabled", "SilentInstalledAppsEnabled",
                        "SystemPaneSuggestionsEnabled", "PreInstalledAppsEnabled" })
                    {
                        await TryRunRegAsync(string.Format("add \"{0}\" /v {1} /t REG_DWORD /d 0 /f", cdm, valName), valName, logger, ct);
                    }
                }
            }
            finally
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                ProcessRunner.RunSync("reg.exe", "unload " + defHive);
            }

            string swDat = Path.Combine(mountInstall, @"Windows\System32\config\SOFTWARE");
            string swHive = @"HKLM\OFFLINE_SOFTWARE_WIN11";
            await RunRegAsync(string.Format("load {0} \"{1}\"", swHive, swDat), logger, ct);
            try
            {
                if (config.RemoveEdge)
                {
                    await RunRegAsync(string.Format("add \"{0}\\Microsoft\\EdgeUpdateDev\" /v AllowUninstall /t REG_DWORD /d 1 /f", swHive), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\WOW6432Node\\Microsoft\\EdgeUpdateDev\" /v AllowUninstall /t REG_DWORD /d 1 /f", swHive), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\Microsoft\\EdgeUpdate\" /v DoNotUpdateToEdgeWithChromium /t REG_DWORD /d 1 /f", swHive), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\Policies\\Microsoft\\EdgeUpdate\" /v DoNotUpdateToEdgeWithChromium /t REG_DWORD /d 1 /f", swHive), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\Policies\\Microsoft\\EdgeUpdate\" /v UpdateDefault /t REG_DWORD /d 0 /f", swHive), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\Policies\\Microsoft\\EdgeUpdate\" /v InstallDefault /t REG_DWORD /d 0 /f", swHive), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\Policies\\Microsoft\\EdgeUpdate\" /v CreateDesktopShortcutDefault /t REG_DWORD /d 0 /f", swHive), logger, ct);
                }
                if (config.SuppressConsumerBloat)
                {
                    await RunRegAsync(string.Format("add \"{0}\\Policies\\Microsoft\\Windows\\CloudContent\" /v DisableWindowsConsumerFeatures /t REG_DWORD /d 1 /f", swHive), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\Policies\\Microsoft\\Windows\\CloudContent\" /v DisableSoftLanding /t REG_DWORD /d 1 /f", swHive), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\Policies\\Microsoft\\Windows\\CloudContent\" /v DisableWindowsSpotlightFeatures /t REG_DWORD /d 1 /f", swHive), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\Policies\\Microsoft\\Dsh\" /v AllowNewsAndInterests /t REG_DWORD /d 0 /f", swHive), logger, ct);
                    await RunRegAsync(string.Format("add \"{0}\\Policies\\Microsoft\\Windows\\Windows Search\" /v EnableDynamicContentInWSB /t REG_DWORD /d 0 /f", swHive), logger, ct);
                }
                if (config.BypassMicrosoftAccount)
                {
                    await RunRegAsync(string.Format("add \"{0}\\Microsoft\\Windows\\CurrentVersion\\OOBE\" /v BypassNRO /t REG_DWORD /d 1 /f", swHive), logger, ct);
                }
            }
            finally
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                ProcessRunner.RunSync("reg.exe", "unload " + swHive);
            }

            if (config.DisableBitLocker)
            {
                string sysDat = Path.Combine(mountInstall, @"Windows\System32\config\SYSTEM");
                string sysHive = @"HKLM\OFFLINE_SYSTEM_WIN11";
                await RunRegAsync(string.Format("load {0} \"{1}\"", sysHive, sysDat), logger, ct);
                try
                {
                    await RunRegAsync(string.Format("add \"{0}\\ControlSet001\\Control\\BitLocker\" /v PreventDeviceEncryption /t REG_DWORD /d 1 /f", sysHive), logger, ct);
                }
                finally
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    ProcessRunner.RunSync("reg.exe", "unload " + sysHive);
                }
            }
        }

        private static async Task ApplyBootLabConfigBypassAsync(string mountBoot, DeployLogger logger, CancellationToken ct)
        {
            string sysDat = Path.Combine(mountBoot, @"Windows\System32\config\SYSTEM");
            string bootSys = @"HKLM\OFFLINE_BOOT_SYSTEM";
            await RunRegAsync(string.Format("load {0} \"{1}\"", bootSys, sysDat), logger, ct);
            try
            {
                string lab = bootSys + @"\Setup\LabConfig";
                foreach (string val in new string[] { "BypassTPMCheck", "BypassSecureBootCheck", "BypassRAMCheck", "BypassStorageCheck", "BypassCPUCheck" })
                {
                    await RunRegAsync(string.Format("add \"{0}\" /v {1} /t REG_DWORD /d 1 /f", lab, val), logger, ct);
                }
                logger.Log("[OK] Applied LabConfig TPM/SecureBoot/RAM bypass in boot.wim.");
            }
            finally
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                ProcessRunner.RunSync("reg.exe", "unload " + bootSys);
            }
        }

        private static void StageSoftwareAndScripts(
            string isoExtracted,
            string mountInstall,
            string appsWork,
            string acerAppsSource,
            IsoBuildConfig config,
            DeployLogger logger)
        {
            string scriptsDir = Path.Combine(mountInstall, @"Windows\Setup\Scripts");
            string installersDir = Path.Combine(scriptsDir, "Installers");
            string acerDir = Path.Combine(installersDir, "AcerApps");
            string optDir = Path.Combine(installersDir, "OptionalApps");
            Directory.CreateDirectory(scriptsDir);
            Directory.CreateDirectory(installersDir);
            Directory.CreateDirectory(acerDir);
            Directory.CreateDirectory(optDir);

            bool hasOffice = false;
            bool hasChromeMsi = false;
            string chromeFileName = null;
            var optionalEntries = new List<StagedAppItem>();

            if (config.StagedApps != null)
            {
                foreach (StagedAppItem item in config.StagedApps)
                {
                    if (!item.IsEnabled || !File.Exists(item.FullPath)) { continue; }
                    if (item.IsOffice)
                    {
                        File.Copy(item.FullPath, Path.Combine(installersDir, "OfficeSetup.exe"), true);
                        hasOffice = true;
                        logger.Log("[OK] Staged OfficeSetup.exe");
                    }
                    else if (item.IsChrome)
                    {
                        File.Copy(item.FullPath, Path.Combine(installersDir, item.FileName), true);
                        hasChromeMsi = true;
                        chromeFileName = item.FileName;
                        logger.Log("[OK] Staged local Chrome installer: " + item.FileName);
                    }
                    else
                    {
                        File.Copy(item.FullPath, Path.Combine(optDir, item.FileName), true);
                        optionalEntries.Add(item);
                        logger.Log("[OK] Staged optional installer: " + item.FileName);
                    }
                }
            }

            if (hasOffice)
            {
                string officeXml = string.Format(
                    "<Configuration>\r\n" +
                    "  <Add OfficeClientEdition=\"64\" Channel=\"{0}\">\r\n" +
                    "    <Product ID=\"{1}\">\r\n" +
                    "      <Language ID=\"{2}\" />\r\n" +
                    "    </Product>\r\n" +
                    "  </Add>\r\n" +
                    "  <Display Level=\"None\" AcceptEULA=\"TRUE\" />\r\n" +
                    "  <Property Name=\"AUTOACTIVATE\" Value=\"0\" />\r\n" +
                    "</Configuration>\r\n",
                    config.OfficeChannel ?? "Current",
                    config.OfficeProductId ?? "O365HomePremRetail",
                    config.OfficeLanguage ?? "MatchOS");
                File.WriteAllText(Path.Combine(installersDir, "configuration.xml"), officeXml, new UTF8Encoding(false));
            }

            if (config.SetChromeDefault)
            {
                string assocSrc = Path.Combine(appsWork, "ChromeAssociations.xml");
                if (File.Exists(assocSrc))
                {
                    File.Copy(assocSrc, Path.Combine(installersDir, "ChromeAssociations.xml"), true);
                }
            }

            if (config.StageOEMDriverApps && !string.IsNullOrEmpty(acerAppsSource) && Directory.Exists(acerAppsSource))
            {
                foreach (string name in new string[] { "EmdoorCameraService", "EmdoorMicControl", "EmdoorPowerModeUtil" })
                {
                    string src = Path.Combine(acerAppsSource, name);
                    if (Directory.Exists(src))
                    {
                        CopyDirectory(src, Path.Combine(acerDir, name));
                        logger.Log("[OK] Staged Acer APP utility: " + name);
                    }
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("setlocal enabledelayedexpansion");
            sb.AppendLine("set \"LOG=%WINDIR%\\Temp\\AppInstall.log\"");
            sb.AppendLine("set \"DONE=%WINDIR%\\Temp\\SetupComplete.done\"");
            sb.AppendLine("if exist \"%DONE%\" exit /b 0");
            sb.AppendLine("echo ====================================================== >> \"%LOG%\"");
            sb.AppendLine("echo [%date% %time%] Starting SetupComplete.cmd >> \"%LOG%\"");
            sb.AppendLine("echo done > \"%DONE%\"");
            sb.AppendLine("set \"INST=%~dp0Installers\"");

            if (config.ConfigureDownloadsFolder && !string.IsNullOrWhiteSpace(config.DownloadsFolderPath))
            {
                string dl = config.DownloadsFolderPath.Trim();
                string dlRoot = Path.GetPathRoot(dl);
                sb.AppendLine(string.Format("if exist \"{0}\" if not exist \"{1}\" mkdir \"{1}\"", dlRoot, dl));
            }

            if (config.RemoveEdge)
            {
                sb.AppendLine("echo [%date% %time%] Removing Microsoft Edge... >> \"%LOG%\"");
                sb.AppendLine("reg add \"HKLM\\SOFTWARE\\Microsoft\\EdgeUpdateDev\" /v AllowUninstall /t REG_DWORD /d 1 /f >> \"%LOG%\" 2>&1");
                sb.AppendLine("reg add \"HKLM\\SOFTWARE\\WOW6432Node\\Microsoft\\EdgeUpdateDev\" /v AllowUninstall /t REG_DWORD /d 1 /f >> \"%LOG%\" 2>&1");
                sb.AppendLine("for /d %%I in (\"%PROGRAMFILES(X86)%\\Microsoft\\Edge\\Application\\*\") do (");
                sb.AppendLine("    if exist \"%%I\\Installer\\setup.exe\" (");
                sb.AppendLine("        \"%%I\\Installer\\setup.exe\" --uninstall --system-level --verbose-logging --force-uninstall >> \"%LOG%\" 2>&1");
                sb.AppendLine("        echo [%date% %time%] Edge uninstall exit=!errorlevel! >> \"%LOG%\"");
                sb.AppendLine("    )");
                sb.AppendLine(")");
                sb.AppendLine("if exist \"C:\\Users\\Public\\Desktop\\Microsoft Edge.lnk\" del /f /q \"C:\\Users\\Public\\Desktop\\Microsoft Edge.lnk\" >nul 2>&1");
                sb.AppendLine("if exist \"C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\Microsoft Edge.lnk\" del /f /q \"C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\Microsoft Edge.lnk\" >nul 2>&1");
                sb.AppendLine("schtasks /Change /TN \"\\MicrosoftEdgeUpdateTaskMachineCore\" /DISABLE >nul 2>&1");
                sb.AppendLine("schtasks /Change /TN \"\\MicrosoftEdgeUpdateTaskMachineUA\" /DISABLE >nul 2>&1");
            }

            if (hasChromeMsi && !string.IsNullOrEmpty(chromeFileName))
            {
                sb.AppendLine("echo [%date% %time%] Installing Google Chrome... >> \"%LOG%\"");
                if (chromeFileName.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                {
                    sb.AppendLine(string.Format("msiexec.exe /i \"%INST%\\{0}\" /qn /norestart >> \"%LOG%\" 2>&1", chromeFileName));
                }
                else
                {
                    sb.AppendLine(string.Format("\"%INST%\\{0}\" /silent /install >> \"%LOG%\" 2>&1", chromeFileName));
                }
                sb.AppendLine("echo [%date% %time%] Chrome install exit=!errorlevel! >> \"%LOG%\"");
            }

            if (config.SetChromeDefault)
            {
                sb.AppendLine("if exist \"%INST%\\ChromeAssociations.xml\" dism.exe /Online /Import-DefaultAppAssociations:\"%INST%\\ChromeAssociations.xml\" >> \"%LOG%\" 2>&1");
            }

            if (config.StageOEMDriverApps)
            {
                sb.AppendLine("if exist \"%INST%\\AcerApps\\EmdoorCameraService\\EmCameraServices.exe\" (");
                sb.AppendLine("    if not exist \"C:\\Users\\Public\\OEM\\Camera\" mkdir \"C:\\Users\\Public\\OEM\\Camera\"");
                sb.AppendLine("    xcopy \"%INST%\\AcerApps\\EmdoorCameraService\\*.*\" \"C:\\Users\\Public\\OEM\\Camera\\\" /Y /I >> \"%LOG%\" 2>&1");
                sb.AppendLine("    sc query EmdoorCameraService >nul 2>&1 || sc create EmdoorCameraService binPath= \"C:\\Users\\Public\\OEM\\Camera\\EmCameraServices.exe\" DisplayName= \"EmdoorCameraService\" start= auto >> \"%LOG%\" 2>&1");
                sb.AppendLine("    sc start EmdoorCameraService >> \"%LOG%\" 2>&1");
                sb.AppendLine(")");
                sb.AppendLine("if exist \"%INST%\\AcerApps\\EmdoorMicControl\\DNSLaptopMicrophoneControlService.exe\" (");
                sb.AppendLine("    if not exist \"C:\\Users\\Public\\OEM\\MIC\" mkdir \"C:\\Users\\Public\\OEM\\MIC\"");
                sb.AppendLine("    xcopy \"%INST%\\AcerApps\\EmdoorMicControl\\*.*\" \"C:\\Users\\Public\\OEM\\MIC\\\" /E /Y /I >> \"%LOG%\" 2>&1");
                sb.AppendLine("    sc query DNSLaptopMicrophoneControlService >nul 2>&1 || sc create DNSLaptopMicrophoneControlService binPath= \"C:\\Users\\Public\\OEM\\MIC\\DNSLaptopMicrophoneControlService.exe\" DisplayName= \"DNSLaptopMicrophoneControlService\" start= auto >> \"%LOG%\" 2>&1");
                sb.AppendLine("    sc start DNSLaptopMicrophoneControlService >> \"%LOG%\" 2>&1");
                sb.AppendLine(")");
                sb.AppendLine("for %%F in (\"%INST%\\AcerApps\\EmdoorPowerModeUtil\\PowerModeUtilSetup*.exe\") do (");
                sb.AppendLine("    \"%%~fF\" /verysilent /norestart >> \"%LOG%\" 2>&1");
                sb.AppendLine(")");
            }

            foreach (StagedAppItem app in optionalEntries)
            {
                if (app.FileName.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                {
                    string args = string.IsNullOrWhiteSpace(app.SilentArgs) ? "/qn /norestart" : app.SilentArgs;
                    sb.AppendLine(string.Format("msiexec.exe /i \"%INST%\\OptionalApps\\{0}\" {1} >> \"%LOG%\" 2>&1", app.FileName, args));
                }
                else
                {
                    string args = string.IsNullOrWhiteSpace(app.SilentArgs) ? "/S" : app.SilentArgs;
                    sb.AppendLine(string.Format("\"%INST%\\OptionalApps\\{0}\" {1} >> \"%LOG%\" 2>&1", app.FileName, args));
                }
                sb.AppendLine(string.Format("echo [%date% %time%] {0} exit=!errorlevel! >> \"%LOG%\"", app.FileName));
            }

            if (hasOffice)
            {
                sb.AppendLine("if exist \"%INST%\\OfficeSetup.exe\" (");
                sb.AppendLine("    set /a NET_WAIT=0");
                sb.AppendLine("    :wait_net");
                sb.AppendLine("    nslookup officecdn.microsoft.com >nul 2>&1");
                sb.AppendLine("    if !errorlevel! equ 0 goto net_ready");
                sb.AppendLine("    ping -n 1 1.1.1.1 >nul 2>&1");
                sb.AppendLine("    if !errorlevel! equ 0 goto net_ready");
                sb.AppendLine("    set /a NET_WAIT+=1");
                sb.AppendLine("    if !NET_WAIT! geq 24 goto net_ready");
                sb.AppendLine("    timeout /t 5 /nobreak >nul");
                sb.AppendLine("    goto wait_net");
                sb.AppendLine("    :net_ready");
                sb.AppendLine("    \"%INST%\\OfficeSetup.exe\" /configure \"%INST%\\configuration.xml\" >> \"%LOG%\" 2>&1");
                sb.AppendLine("    echo [%date% %time%] OfficeSetup.exe exit=!errorlevel! >> \"%LOG%\"");
                sb.AppendLine(")");
            }

            sb.AppendLine("echo [%date% %time%] SetupComplete.cmd finished. >> \"%LOG%\"");
            sb.AppendLine("exit /b 0");
            File.WriteAllText(Path.Combine(scriptsDir, "SetupComplete.cmd"), sb.ToString(), Encoding.ASCII);

            if (config.IncludeOemPostOobeBypass || config.BypassMicrosoftAccount)
            {
                string unattend = BuildAutounattendXml(config.IncludeOemPostOobeBypass, config.BypassMicrosoftAccount, config.BypassTpmAndRam);
                File.WriteAllText(Path.Combine(isoExtracted, "autounattend.xml"), unattend, new UTF8Encoding(false));
            }
            logger.Log("[OK] Staged SetupComplete.cmd and autounattend.xml.");
        }

        public static string BuildAutounattendXml(bool postOobe, bool bypassNro, bool bypassTpm)
        {
            var cmds = new List<string>();
            int order = 1;
            if (postOobe)
            {
                cmds.Add(string.Format(
                    "        <RunSynchronousCommand wcm:action=\"add\">\r\n" +
                    "          <Order>{0}</Order>\r\n" +
                    "          <Description>Trigger SetupComplete.cmd via PostOobe on OEM firmware keys</Description>\r\n" +
                    "          <Path>reg add \"HKLM\\SYSTEM\\Setup\\FirstBoot\\PostOobe\" /v SetupComplete /t REG_SZ /d \"cmd.exe /c C:\\Windows\\Setup\\Scripts\\SetupComplete.cmd\" /f</Path>\r\n" +
                    "        </RunSynchronousCommand>", order++));
            }
            if (bypassNro)
            {
                cmds.Add(string.Format(
                    "        <RunSynchronousCommand wcm:action=\"add\">\r\n" +
                    "          <Order>{0}</Order>\r\n" +
                    "          <Description>Allow local account OOBE BypassNRO</Description>\r\n" +
                    "          <Path>reg add \"HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\OOBE\" /v BypassNRO /t REG_DWORD /d 1 /f</Path>\r\n" +
                    "        </RunSynchronousCommand>", order++));
            }

            string winPeBlock = "";
            if (bypassTpm)
            {
                winPeBlock =
                    "  <settings pass=\"windowsPE\">\r\n" +
                    "    <component name=\"Microsoft-Windows-Setup\" processorArchitecture=\"amd64\" publicKeyToken=\"31bf3856ad364e35\" language=\"neutral\" versionScope=\"nonSxS\" xmlns:wcm=\"http://schemas.microsoft.com/WMIConfig/2002/State\">\r\n" +
                    "      <RunSynchronous>\r\n" +
                    "        <RunSynchronousCommand wcm:action=\"add\"><Order>1</Order><Path>reg add HKLM\\SYSTEM\\Setup\\LabConfig /v BypassTPMCheck /t REG_DWORD /d 1 /f</Path></RunSynchronousCommand>\r\n" +
                    "        <RunSynchronousCommand wcm:action=\"add\"><Order>2</Order><Path>reg add HKLM\\SYSTEM\\Setup\\LabConfig /v BypassSecureBootCheck /t REG_DWORD /d 1 /f</Path></RunSynchronousCommand>\r\n" +
                    "        <RunSynchronousCommand wcm:action=\"add\"><Order>3</Order><Path>reg add HKLM\\SYSTEM\\Setup\\LabConfig /v BypassRAMCheck /t REG_DWORD /d 1 /f</Path></RunSynchronousCommand>\r\n" +
                    "      </RunSynchronous>\r\n" +
                    "    </component>\r\n" +
                    "  </settings>\r\n";
            }

            string specBlock = "";
            if (cmds.Count > 0)
            {
                specBlock =
                    "  <settings pass=\"specialize\">\r\n" +
                    "    <component name=\"Microsoft-Windows-Deployment\" processorArchitecture=\"amd64\" publicKeyToken=\"31bf3856ad364e35\" language=\"neutral\" versionScope=\"nonSxS\" xmlns:wcm=\"http://schemas.microsoft.com/WMIConfig/2002/State\">\r\n" +
                    "      <RunSynchronous>\r\n" +
                    string.Join("\r\n", cmds) + "\r\n" +
                    "      </RunSynchronous>\r\n" +
                    "    </component>\r\n" +
                    "  </settings>\r\n";
            }

            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
                   "<unattend xmlns=\"urn:schemas-microsoft-com:unattend\">\r\n" +
                   winPeBlock + specBlock +
                   "</unattend>\r\n";
        }

        private static string BuildChromeAssociationsXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
                   "<DefaultAssociations>\r\n" +
                   "  <Association Identifier=\".htm\" ProgId=\"ChromeHTML\" ApplicationName=\"Google Chrome\" />\r\n" +
                   "  <Association Identifier=\".html\" ProgId=\"ChromeHTML\" ApplicationName=\"Google Chrome\" />\r\n" +
                   "  <Association Identifier=\"http\" ProgId=\"ChromeHTML\" ApplicationName=\"Google Chrome\" />\r\n" +
                   "  <Association Identifier=\"https\" ProgId=\"ChromeHTML\" ApplicationName=\"Google Chrome\" />\r\n" +
                   "</DefaultAssociations>\r\n";
        }

        public static string SafeRoboDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) { return dir; }
            string trimmed = dir.Trim().TrimEnd('\\');
            if (trimmed.Length == 2 && trimmed[1] == ':')
            {
                return trimmed + "\\.";
            }
            return trimmed;
        }

        private static string LocateDriversRoot(string root)
        {
            string direct = Path.Combine(root, "Drivers");
            if (Directory.Exists(direct) && Directory.GetFiles(direct, "*.inf", SearchOption.AllDirectories).Length > 0)
            {
                return direct;
            }
            foreach (string sub in Directory.GetDirectories(root))
            {
                string nested = Path.Combine(sub, "Drivers");
                if (Directory.Exists(nested) && Directory.GetFiles(nested, "*.inf", SearchOption.AllDirectories).Length > 0)
                {
                    return nested;
                }
            }
            return null;
        }

        private static void CopyDirectory(string sourceDir, string destDir)
        {
            Directory.CreateDirectory(destDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
            }
            foreach (string sub in Directory.GetDirectories(sourceDir))
            {
                CopyDirectory(sub, Path.Combine(destDir, Path.GetFileName(sub)));
            }
        }

        public static List<EditionInfo> ParseWimInfo(List<string> lines, string hostEdition)
        {
            var list = new List<EditionInfo>();
            EditionInfo current = null;
            foreach (string line in lines)
            {
                Match idxMatch = Regex.Match(line, @"^\s*Index\s*:\s*(\d+)");
                if (idxMatch.Success)
                {
                    current = new EditionInfo();
                    current.Index = int.Parse(idxMatch.Groups[1].Value);
                    list.Add(current);
                    continue;
                }
                if (current == null) { continue; }

                Match nameMatch = Regex.Match(line, @"^\s*Name\s*:\s*(.+)$");
                if (nameMatch.Success)
                {
                    current.Name = nameMatch.Groups[1].Value.Trim();
                    current.MatchesHost = string.Equals(current.Name, hostEdition, StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                Match sizeMatch = Regex.Match(line, @"^\s*Size\s*:\s*([\d,]+)\s*bytes");
                if (sizeMatch.Success)
                {
                    long bytes;
                    if (long.TryParse(sizeMatch.Groups[1].Value.Replace(",", ""), out bytes))
                    {
                        current.SizeGB = Math.Round((double)bytes / (1024.0 * 1024.0 * 1024.0), 2);
                    }
                }
            }
            return list;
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

        private static void DismountIsoSync(string isoPath, DeployLogger logger)
        {
            string cmd = string.Format("Dismount-DiskImage -ImagePath '{0}' -ErrorAction SilentlyContinue | Out-Null",
                isoPath.Replace("'", "''"));
            ProcessRunner.RunSync("powershell.exe", "-NoProfile -Command \"" + cmd.Replace("\"", "\\\"") + "\"");
            logger.Log("[OK] Dismounted ISO: " + Path.GetFileName(isoPath));
        }

        private static async Task RunDismAsync(string args, DeployLogger logger, CancellationToken ct)
        {
            var res = await ProcessRunner.RunAsync("dism.exe", args, delegate(string l) { logger.Log(l); }, ct);
            if (res.ExitCode != 0)
            {
                throw new Exception(string.Format("dism.exe {0} failed with exit code {1}.", args, res.ExitCode));
            }
        }

        private static async Task RunRegAsync(string args, DeployLogger logger, CancellationToken ct)
        {
            var res = await ProcessRunner.RunAsync("reg.exe", args, null, ct);
            if (res.ExitCode != 0)
            {
                throw new Exception(string.Format("reg.exe {0} failed (exit {1}): {2}", args, res.ExitCode, string.Join(" ", res.Lines)));
            }
        }

        private static async Task TryRunRegAsync(string args, string label, DeployLogger logger, CancellationToken ct)
        {
            var res = await ProcessRunner.RunAsync("reg.exe", args, null, ct);
            if (res.ExitCode != 0)
            {
                logger.Log(string.Format("[WARN] Skipped protected registry setting '{0}' (exit {1}): {2}", label, res.ExitCode, string.Join(" ", res.Lines)));
            }
        }

        private static Task CleanupSafetyAsync(string mountInstall, string mountBoot, DeployLogger logger)
        {
            return Task.Run(delegate { CleanupSafetySync(mountInstall, mountBoot, logger); });
        }

        private static void CleanupSafetySync(string mountInstall, string mountBoot, DeployLogger logger)
        {
            foreach (string hive in new string[] {
                @"OFFLINE_DEFAULT_WIN11", @"OFFLINE_SOFTWARE_WIN11", @"OFFLINE_SYSTEM_WIN11", @"OFFLINE_BOOT_SYSTEM" })
            {
                try
                {
                    using (var rk = Registry.LocalMachine.OpenSubKey(hive))
                    {
                        if (rk != null)
                        {
                            rk.Close();
                            GC.Collect();
                            GC.WaitForPendingFinalizers();
                            ProcessRunner.RunSync("reg.exe", @"unload HKLM\" + hive);
                        }
                    }
                }
                catch { }
            }

            foreach (string mp in new string[] { mountBoot, mountInstall })
            {
                if (!string.IsNullOrEmpty(mp) && Directory.Exists(mp))
                {
                    try
                    {
                        ProcessRunner.RunSync("dism.exe", string.Format("/Unmount-Wim /MountDir:\"{0}\" /Discard", mp));
                    }
                    catch { }
                }
            }
            try { ProcessRunner.RunSync("dism.exe", "/Cleanup-Mountpoints"); } catch { }
        }

        private static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                {
                    sb.Append(b.ToString("X2"));
                }
                return sb.ToString();
            }
        }

        private static void ValidateXmlFile(string path)
        {
            var doc = new XmlDocument();
            doc.Load(path);
        }

        private static int CountMatches(List<string> lines, string pattern)
        {
            int c = 0;
            foreach (string l in lines)
            {
                if (Regex.IsMatch(l, pattern, RegexOptions.IgnoreCase)) { c++; }
            }
            return c;
        }
    }
}

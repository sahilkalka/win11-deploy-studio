using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Win11DeployStudio.Services
{
    public class ProcessResult
    {
        public int ExitCode { get; set; }
        public List<string> Lines { get; set; }
    }

    public class ProgressState
    {
        public int CurrentStep { get; set; }
        public int TotalSteps { get; set; }
        public int RemainingSteps { get; set; }
        public string Title { get; set; }
        public int PercentComplete { get; set; }
        public TimeSpan Elapsed { get; set; }
    }

    public class DeployLogger
    {
        private readonly Action<string> _uiLog;
        private readonly object _fileLock = new object();
        private string _logFilePath;

        public DeployLogger(Action<string> uiLog)
        {
            _uiLog = uiLog;
        }

        public void SetLogFile(string path, bool truncate)
        {
            lock (_fileLock)
            {
                _logFilePath = path;
                if (!string.IsNullOrEmpty(path))
                {
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    if (truncate || !File.Exists(path))
                    {
                        File.WriteAllText(path, string.Empty, Encoding.UTF8);
                    }
                }
            }
        }

        public void Log(string message)
        {
            string line = string.Format("[{0}] {1}", DateTime.Now.ToString("HH:mm:ss"), message);
            if (_uiLog != null)
            {
                _uiLog(line);
            }
            lock (_fileLock)
            {
                if (!string.IsNullOrEmpty(_logFilePath))
                {
                    try
                    {
                        File.AppendAllText(_logFilePath, line + Environment.NewLine, Encoding.UTF8);
                    }
                    catch { }
                }
            }
        }
    }

    public static class ProcessRunner
    {
        public static Task<ProcessResult> RunAsync(
            string fileName,
            string arguments,
            Action<string> onLine,
            CancellationToken ct)
        {
            return Task.Run(delegate
            {
                var result = new ProcessResult();
                result.Lines = new List<string>();
                var listLock = new object();

                var psi = new ProcessStartInfo();
                psi.FileName = fileName;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;

                using (var proc = new Process())
                {
                    proc.StartInfo = psi;
                    proc.EnableRaisingEvents = true;

                    var outDone = new ManualResetEventSlim(false);
                    var errDone = new ManualResetEventSlim(false);

                    proc.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data == null)
                        {
                            outDone.Set();
                        }
                        else
                        {
                            string text = e.Data.TrimEnd('\r', '\n');
                            if (text.Length > 0)
                            {
                                lock (listLock) { result.Lines.Add(text); }
                                if (onLine != null) { onLine(text); }
                            }
                        }
                    };

                    proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data == null)
                        {
                            errDone.Set();
                        }
                        else
                        {
                            string text = e.Data.TrimEnd('\r', '\n');
                            if (text.Length > 0)
                            {
                                lock (listLock) { result.Lines.Add(text); }
                                if (onLine != null) { onLine(text); }
                            }
                        }
                    };

                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    while (!proc.WaitForExit(200))
                    {
                        if (ct.IsCancellationRequested)
                        {
                            try
                            {
                                if (!proc.HasExited)
                                {
                                    KillProcessTree(proc.Id);
                                }
                            }
                            catch { }
                            ct.ThrowIfCancellationRequested();
                        }
                    }

                    outDone.Wait(3000);
                    errDone.Wait(3000);
                    result.ExitCode = proc.ExitCode;
                }

                return result;
            }, ct);
        }

        public static int RunSync(string fileName, string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo();
                psi.FileName = fileName;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (var p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit();
                        return p.ExitCode;
                    }
                }
            }
            catch { }
            return -1;
        }

        public static void KillProcessTree(int pid)
        {
            try
            {
                var psi = new ProcessStartInfo("taskkill.exe", string.Format("/PID {0} /T /F", pid));
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (var p = Process.Start(psi))
                {
                    if (p != null) { p.WaitForExit(3000); }
                }
            }
            catch { }
        }
    }
}

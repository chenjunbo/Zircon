using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinSCP;

namespace PatchManager
{
    /// <summary>
    /// The upload pipeline of the patch manager (decision 17: moved out of the window so <c>PatchManager --upload</c> runs it
    /// without one): makes the version of the clean client, downloads the live list, compresses what changed and uploads it
    /// with WinSCP (FTP / SFTP / ...), then the new list. Settings come from PatchManager.ini (<see cref="Config"/>).
    /// </summary>
    public sealed class PatchUploader
    {
        public const string PListFileName = "PList.Bin";
        public const string TempDownloadDirectory = "In";
        public const string ReportDirectory = "Report";

        public long TotalUpload, TotalProgress, TotalProgressPercent;
        public long Speed;
        public bool Error;

        /// <summary>The whole run; false when something failed (the reason was reported).</summary>
        public bool Run(IProgress<string> progress)
        {
            try
            {
                List<PatchInformation> currentVersion = CreateVersion(progress);
                if (currentVersion == null) return false;
                List<PatchInformation> liveVersion = GetPatchInformation(progress);
                List<PatchInformation> patch = CalculatePatch(currentVersion, liveVersion, progress);
                UploadFiles(patch, progress);
                SaveVersion(currentVersion);
                CreateReport(patch);
                progress.Report($"Complete: {patch.Count} files uploaded.");
                return true;
            }
            catch (Exception ex)
            {
                Error = true;
                progress.Report(ex.Message);
                return false;
            }
            finally
            {
                if (Directory.Exists(".\\Patch\\"))
                    Directory.Delete(".\\Patch\\", true);

                if (Directory.Exists(TempDownloadDirectory))
                    Directory.Delete(TempDownloadDirectory, true);
            }
        }

        public void OpenSession(Session session)
        {
            if (session.Opened) return;

            Uri uri = null;

            if (!string.IsNullOrEmpty(Config.Host))
            {
                uri = new Uri(Config.Host);
            }

            if (!Protocol.TryParse(Config.Protocol, true, out Protocol protocol))
            {
                protocol = Protocol.Ftp;
            }

            SessionOptions sessionOptions = new SessionOptions
            {
                Protocol = protocol,
                HostName = uri.Host,
                UserName = Config.Username,
                Password = Config.Password
            };

            if (sessionOptions.Protocol == Protocol.Sftp)
            {
                var fingerprint = session.ScanFingerprint(sessionOptions, "SHA-256");

                sessionOptions.SshHostKeyFingerprint = fingerprint;
            }

            session.Open(sessionOptions);
        }


        public List<PatchInformation> CreateVersion(IProgress<string> progress)
        {
            try
            {
                string[] files = Directory.GetFiles(Config.CleanClient, "*.*", SearchOption.AllDirectories);

                PatchInformation[] list = new PatchInformation[files.Length];
                ParallelOptions po = new ParallelOptions { MaxDegreeOfParallelism = 8 };
                int count = 0;
                Parallel.For(0, files.Length, po, i =>
                {
                    list[i] = new PatchInformation(files[i]);
                    progress.Report($"Version Created: File {Interlocked.Increment(ref count)} of {files.Length}");
                });

                return list.ToList();
            }
            catch (Exception ex)
            {
                progress.Report(ex.Message);
            }

            return null;
        }
        public List<PatchInformation> GetPatchInformation(IProgress<string> progress)
        {
            using Session session = new Session();
            OpenSession(session);

            try
            {
                progress.Report("Downloading Patch Information");

                if (!Directory.Exists(TempDownloadDirectory))
                    Directory.CreateDirectory(TempDownloadDirectory);

                var rootPath = (new Uri(Config.Host)).AbsolutePath;

                TransferOptions transferOptions = new TransferOptions
                {
                    TransferMode = TransferMode.Binary,
                    OverwriteMode = OverwriteMode.Overwrite
                };

                if (!session.FileExists(Path.Combine(rootPath, PListFileName)))
                {
                    progress.Report("Patch Information Not Found");

                    return null;
                }

                var result = session.GetFiles(Path.Combine(rootPath, PListFileName), Path.Combine(TempDownloadDirectory, PListFileName), options: transferOptions);
                result.Check();

                using BinaryReader reader = new BinaryReader(File.Open(Path.Combine(TempDownloadDirectory, PListFileName), FileMode.Open, FileAccess.Read));

                List<PatchInformation> list = new List<PatchInformation>();

                while (reader.BaseStream.Position < reader.BaseStream.Length)
                    list.Add(new PatchInformation(reader));

                return list;
            }
            catch (Exception ex)
            {
                progress.Report(ex.Message);
            }

            return null;
        }
        public List<PatchInformation> CalculatePatch(List<PatchInformation> current, List<PatchInformation> live, IProgress<string> progress)
        {
            List<PatchInformation> patch = new List<PatchInformation>();

            if (current == null) return patch;

            int count = 0;

            Parallel.For(0, current.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                PatchInformation file = current[i];
                PatchInformation lFile = live?.FirstOrDefault(x => x.FileName == file.FileName);

                if (lFile != null && IsMatch(lFile.CheckSum, file.CheckSum))
                {
                    file.CompressedLength = lFile.CompressedLength;
                    return;
                }

                if (!Directory.Exists(".\\Patch\\"))
                    Directory.CreateDirectory(".\\Patch\\");

                string webFileName = file.FileName.Replace("\\", "-") + ".gz";

                file.UploadFileName = ".\\Patch\\" + webFileName;
                file.PatchFileName = Path.Combine(Directory.GetCurrentDirectory(), $"Patch\\{webFileName}");

                file.CompressedLength = Compress(Config.CleanClient + file.FileName, file.PatchFileName);
                Interlocked.Add(ref TotalUpload, file.CompressedLength);

                lock (patch)
                    patch.Add(file);

                progress.Report($"File Created: {Interlocked.Increment(ref count)} of {current.Count}");

            });

            return patch;
        }

        public bool UploadFiles(List<PatchInformation> patch, IProgress<string> progress)
        {
            var rootPath = (new Uri(Config.Host)).AbsolutePath;

            using Session session = new Session();

            int current = 0;

            session.FileTransferProgress += (o, e) =>
            {
                Speed = e.CPS;

                TotalProgress = (long)(e.OverallProgress * TotalUpload);
                TotalProgressPercent = (long)(e.OverallProgress * 100);
            };

            session.FileTransferred += (o, e) =>
            {
                progress.Report($"Files Uploaded: {Interlocked.Increment(ref current)} of {patch.Count}");
            };

            OpenSession(session);

            TransferOptions transferOptions = new TransferOptions
            {
                TransferMode = TransferMode.Binary,
                OverwriteMode = OverwriteMode.Overwrite
            };

            if (!session.FileExists(rootPath))
            {
                session.CreateDirectory(rootPath);
            }

            var result = session.PutFilesToDirectory(".\\Patch\\", rootPath, options: transferOptions);
            result.Check();

            return true;
        }

        public void SaveVersion(List<PatchInformation> current)
        {
            if (!Directory.Exists(".\\Patch\\"))
                Directory.CreateDirectory(".\\Patch\\");

            using (MemoryStream mStream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(mStream))
            {
                foreach (PatchInformation info in current)
                    info.Save(writer);

                var tempFilePath = Path.Combine(".\\Patch\\", PListFileName).Replace(@"\", "/");

                File.WriteAllBytes(tempFilePath, mStream.ToArray());

                var rootPath = (new Uri(Config.Host)).AbsolutePath;

                using Session session = new Session();

                session.FileTransferProgress += (o, e) =>
                {
                };

                session.FileTransferred += (o, e) =>
                {
                };

                OpenSession(session);

                TransferOptions transferOptions = new TransferOptions
                {
                    TransferMode = TransferMode.Binary,
                    OverwriteMode = OverwriteMode.Overwrite
                };

                var result = session.PutFileToDirectory(tempFilePath, rootPath, options: transferOptions);
            }
        }

        public static void CreateReport(IEnumerable<PatchInformation> patch)
        {
            DateTime created = DateTime.Now;

            Directory.CreateDirectory(ReportDirectory);

            List<string> updatedFiles = patch
                .Select(info => info.FileName)
                .OrderBy(fileName => fileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            List<string> report = new List<string>
            {
                $"Patch update report - {created:yyyy-MM-dd HH:mm:ss}",
                $"Files updated: {updatedFiles.Count}",
                string.Empty
            };

            report.AddRange(updatedFiles);

            string reportPath = Path.Combine(ReportDirectory, $"PatchReport_{created:yyyy-MM-dd_HH-mm-ss}.log");
            File.WriteAllLines(reportPath, report, Encoding.UTF8);
        }


        #region Helpers
        public static bool IsMatch(byte[] a, byte[] b, long offSet = 0)
        {
            if (b == null || a == null || b.Length + offSet > a.Length || offSet < 0) return false;

            for (int i = 0; i < b.Length; i++)
                if (a[offSet + i] != b[i])
                    return false;

            return true;
        }
        public static long Compress(string sourceFile, string destFile)
        {
            var dir = Path.GetDirectoryName(destFile);

            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            using (FileStream tofile = File.Create(destFile))
            using (FileStream fromfile = File.OpenRead(sourceFile))
            {
                using (GZipStream gStream = new GZipStream(tofile, CompressionMode.Compress, true))
                    fromfile.CopyTo(gStream);

                return tofile.Length;
            }
        }
        #endregion
    }
}

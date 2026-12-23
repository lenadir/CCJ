using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using CCJ.Forms;
using CCJ.Models;
using CCJ.Services;
using NUnit.Framework;

namespace CCJ.Tests
{
    /// <summary>
    /// Which files are listed as failed. The log text has the layout captured from a real robocopy
    /// on a French Windows, and the last test runs the real robocopy against a locked file.
    /// </summary>
    [TestFixture]
    public class FailedFilesTests
    {
        private const string Src = @"\\srv\vox\in\";
        // robocopy really ends this line with CR CR LF.
        private const string InUse = "Le processus ne peut pas acceder au fichier.\r\r\n";
        private const string Wait = "Attente de 30 secondes... Nouvel essai...\r\n";
        private const string GaveUp = "\r\nERREUR : NOMBRE DE TENTATIVES ATTEINT.\r\n\r\n";
        private const string Rule = "------------------------------------------------------------------------------\r\n";

        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = ProgressTestSupport.NewTempDir("CCJ_FailedTests_");
        }

        [TearDown]
        public void TearDown()
        {
            ProgressTestSupport.DeleteQuietly(_dir);
        }

        private static string Error(int code, string path)
        {
            return "2026/12/23 08:48:04 ERREUR " + code + " (0x" + code.ToString("X8") + ") Copie du fichier " + path + "\r\n";
        }

        private static string Try(string name, string after)
        {
            return ProgressTestSupport.FileLine(name, 52) + Error(32, Src + name) + InUse + after;
        }

        private IList<FailedFile> Read(string body)
        {
            string path = Path.Combine(_dir, "NADIR_2026-12-23_08-00-00.log");
            File.WriteAllText(path, ProgressTestSupport.Header("now") + ProgressTestSupport.DirLine(Src, 3) + body);
            return new FailedFilesReader().Read(path).Files;
        }

        [Test]
        public void A_file_robocopy_gave_up_on_is_listed_once_with_its_full_path()
        {
            IList<FailedFile> files = Read(Try("a b.txt", Wait) + Try("a b.txt", GaveUp) +
                                           ProgressTestSupport.FileLine("ok.txt", 5) + Rule);

            Assert.That(files.Count, Is.EqualTo(1));
            Assert.That(files[0].Path, Is.EqualTo(Src + "a b.txt"));
            Assert.That(files[0].ErrorCode, Is.EqualTo(32));
            Assert.That(files[0].Cause, Is.EqualTo("File in use"));
            Assert.That(files[0].Reason, Is.EqualTo(InUse.Trim()));
            Assert.That(files[0].Tries, Is.EqualTo(2));
            Assert.That(files[0].GaveUp, Is.True);
        }

        [Test]
        public void A_file_whose_retry_worked_is_not_listed()
        {
            string retried = Try("a.txt", Wait) + ProgressTestSupport.FileLine("a.txt", 52);

            Assert.That(Read(retried + ProgressTestSupport.FileLine("ok.txt", 5)), Is.Empty, "the next file started");
            Assert.That(Read(retried + "\r\n" + Rule), Is.Empty, "or the summary came");
        }

        [Test]
        public void A_file_still_being_retried_when_the_log_ends_is_listed_as_not_given_up()
        {
            IList<FailedFile> files = Read(Try("a.txt", Wait) + ProgressTestSupport.FileLine("a.txt", 52));

            Assert.That(files.Count, Is.EqualTo(1));
            Assert.That(files[0].GaveUp, Is.False);
            Assert.That(new FailureReport("x.log", files, true).StateOf(files[0]), Is.EqualTo("Retrying"));
            Assert.That(new FailureReport("x.log", files, false).StateOf(files[0]), Is.EqualTo("Interrupted"));
        }

        [Test]
        public void The_same_name_in_two_folders_is_two_failures()
        {
            string other = Src + @"sub dir\";
            IList<FailedFile> files = Read(Try("a.txt", GaveUp) + ProgressTestSupport.DirLine(other, 1) +
                ProgressTestSupport.FileLine("a.txt", 52) + Error(5, other + "a.txt") + "Acces refuse.\r\n" + GaveUp);

            Assert.That(files.Count, Is.EqualTo(2));
            Assert.That(files[1].Path, Is.EqualTo(other + "a.txt"));
            Assert.That(files[1].Cause, Is.EqualTo("Access denied"));
        }

        [Test]
        public void An_error_naming_the_destination_copy_is_listed_under_the_source_path()
        {
            IList<FailedFile> files = Read(
                "\t*EXTRA Dir        -1\t\\\\nas\\out\\old\\\r\n" +
                ProgressTestSupport.FileLine("a.txt", 52) + Error(112, @"\\nas\out\a.txt") + "Disque plein.\r\n" + GaveUp);

            Assert.That(files[0].Path, Is.EqualTo(Src + "a.txt"));
        }

        [Test]
        public void A_folder_that_cannot_be_processed_is_listed_too()
        {
            IList<FailedFile> files = Read(Error(5, Src + @"denied\") + "Acces refuse.\r\n" + GaveUp + Rule);

            Assert.That(files.Count, Is.EqualTo(1));
            Assert.That(files[0].IsDirectory, Is.True);
        }

        [Test]
        public void The_newest_log_of_exactly_that_folder_is_used()
        {
            File.WriteAllText(Path.Combine(_dir, "NADIR_2026-01-02_00-00-00.log"), "");
            string newest = Path.Combine(_dir, "NADIR_2026-02-01_00-00-00.log");
            File.WriteAllText(newest, "");
            File.WriteAllText(Path.Combine(_dir, "NADIR_B_2026-03-01_00-00-00.log"), "");

            Assert.That(FailedFilesReader.FindLatest(_dir, "NADIR"), Is.EqualTo(newest));
            Assert.That(new FailedFilesReader().ReadLatest(_dir, "OTHER"), Is.Null);
        }

        [Test]
        public void The_monitor_lists_failures_and_does_not_count_them_as_copied()
        {
            string log = Path.Combine(_dir, "NADIR_2026-12-23_08-00-00.log");
            string master = Path.Combine(_dir, "master.log");
            DateTime start = DateTime.Now.AddSeconds(-1);
            File.WriteAllText(master, ProgressTestSupport.Started("NADIR"));
            File.WriteAllText(log, ProgressTestSupport.Header("one") + ProgressTestSupport.DirLine(Src, 3) +
                Try("bad.txt", Wait) + Try("bad.txt", GaveUp) + ProgressTestSupport.FileLine("ok.txt", 5));

            TrackedRun run = new TrackedRun();
            run.Job = ProgressTestSupport.Job("Folder1", "NADIR");
            run.LogsDir = _dir;
            run.StartedAt = start;
            run.MasterBaseline = 0;
            CopyProgressMonitor monitor = new CopyProgressMonitor(run, null);

            CopyProgress p = monitor.Poll(DateTime.Now);
            Assert.That(p.FailedFiles.Count, Is.EqualTo(1));
            Assert.That(p.FilesDone, Is.EqualTo(0), "bad.txt failed and ok.txt is still in flight");

            // The next attempt starts the log afresh, and this time everything is copied.
            File.WriteAllText(log, ProgressTestSupport.Header("two") + ProgressTestSupport.DirLine(Src, 3) +
                ProgressTestSupport.FileLine("bad.txt", 52) + "\r\n" + Rule);
            ProgressTestSupport.Append(master, ProgressTestSupport.Success("NADIR", log));

            p = monitor.Poll(DateTime.Now);
            Assert.That(p.Phase, Is.EqualTo(CopyPhase.Finished));
            Assert.That(p.FailedFiles, Is.Empty);
        }

        [Test]
        public void The_chart_counts_by_cause_and_folds_the_rest_into_other()
        {
            List<FailedFile> files = new List<FailedFile>();
            foreach (int code in new int[] { 5, 32, 32, 33, 112, 206 })
                files.Add(new FailedFile { Path = "x", ErrorCode = code });

            List<KeyValuePair<string, int>> causes = FailureCauseChart.Count(files);
            Assert.That(causes[0].Key, Is.EqualTo("File in use"));
            Assert.That(causes[0].Value, Is.EqualTo(3));

            List<KeyValuePair<string, int>> shown = FailureCauseChart.Fit(causes, 2);
            Assert.That(shown.Count, Is.EqualTo(2));
            Assert.That(shown[1].Key, Is.EqualTo("Other"));
            Assert.That(shown[1].Value, Is.EqualTo(3));
        }

        [Test]
        public void A_real_robocopy_with_a_locked_file_is_read_correctly()
        {
            string src = Path.Combine(_dir, "src");
            string sub = Path.Combine(src, "sub dir");
            Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(src, "ok.txt"), "fine");
            string locked = Path.Combine(sub, "locked file.txt");
            File.WriteAllText(locked, "held");
            string log = Path.Combine(_dir, "NADIR_2026-12-23_08-00-00.log");

            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                ProcessStartInfo info = new ProcessStartInfo("robocopy.exe",
                    "\"" + src + "\" \"" + Path.Combine(_dir, "dst") +
                    "\" /E /Z /XJ /R:1 /W:1 /COPY:DAT /DCOPY:T /NP /LOG:\"" + log + "\"");
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                using (Process process = Process.Start(info))
                {
                    Assert.That(process.WaitForExit(30000), Is.True);
                    Assert.That(process.ExitCode, Is.GreaterThanOrEqualTo(8));
                }
            }

            IList<FailedFile> files = new FailedFilesReader().Read(log).Files;
            Assert.That(files.Count, Is.EqualTo(1));
            Assert.That(files[0].Path, Is.EqualTo(locked).IgnoreCase);
            Assert.That(files[0].ErrorCode, Is.EqualTo(32));
            Assert.That(files[0].Tries, Is.EqualTo(2));
            Assert.That(files[0].GaveUp, Is.True);
        }
    }
}

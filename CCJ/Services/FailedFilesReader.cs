using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using CCJ.Models;

namespace CCJ.Services
{
    /// <summary>
    /// Finds the newest robocopy log of a job and lists what failed in it, so failures of a run
    /// that happened while CCJ was closed are shown too. Read only, and it never locks the log.
    /// A log that has not changed is not read twice.
    /// </summary>
    public class FailedFilesReader
    {
        private class Entry
        {
            public long Length;
            public DateTime Written;
            public FailureReport Report;
        }

        private readonly Dictionary<string, Entry> _cache =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The script names its log FOLDER_yyyy-MM-dd_HH-mm-ss.log.</summary>
        public static Regex LogNameRegex(string folder)
        {
            return new Regex(
                "^" + Regex.Escape(folder) + @"_\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.log$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>Null when the job has no robocopy log yet.</summary>
        public FailureReport ReadLatest(string logsDir, string folder)
        {
            string path = FindLatest(logsDir, (folder ?? "").Trim());
            return path == null ? null : Read(path);
        }

        public static string FindLatest(string logsDir, string folder)
        {
            if (string.IsNullOrEmpty(logsDir) || string.IsNullOrEmpty(folder) || !Directory.Exists(logsDir))
                return null;

            Regex shape = LogNameRegex(folder);
            string best = null;
            foreach (string path in Directory.GetFiles(logsDir, folder + "_*.log"))
            {
                if (!shape.IsMatch(Path.GetFileName(path))) continue;

                // The stamp sorts by date as plain text.
                if (best == null || string.Compare(path, best, StringComparison.OrdinalIgnoreCase) > 0)
                    best = path;
            }
            return best;
        }

        public FailureReport Read(string path)
        {
            FileInfo info = new FileInfo(path);
            long length = info.Length;
            DateTime written = info.LastWriteTimeUtc;

            lock (_cache)
            {
                Entry known;
                if (_cache.TryGetValue(path, out known) && known.Length == length && known.Written == written)
                    return known.Report;
            }

            FailedFileTracker tracker = new FailedFileTracker();
            using (FileStream stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader reader = new StreamReader(stream, ScriptGenerator.BatchEncoding, false))
            {
                string line;
                while ((line = ReadLine(reader)) != null)
                    tracker.Add(line, RobocopyLogParser.Parse(line));
            }

            Entry entry = new Entry();
            entry.Length = length;
            entry.Written = written;
            entry.Report = new FailureReport(path, tracker.Snapshot(), false);
            lock (_cache)
            {
                _cache[path] = entry;
            }
            return entry.Report;
        }

        /// <summary>
        /// Splits on line feeds only. robocopy ends an error message with CR CR LF, which
        /// TextReader.ReadLine would turn into an extra blank line, and a blank line after an
        /// error means robocopy gave up.
        /// </summary>
        private static string ReadLine(TextReader reader)
        {
            int c = reader.Read();
            if (c < 0) return null;

            StringBuilder line = new StringBuilder();
            while (c >= 0 && c != '\n')
            {
                line.Append((char)c);
                c = reader.Read();
            }
            return line.ToString().TrimEnd('\r');
        }
    }
}

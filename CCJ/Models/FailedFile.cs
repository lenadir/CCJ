using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CCJ.Models
{
    /// <summary>One file (or folder) robocopy could not copy, read from its log.</summary>
    public class FailedFile
    {
        /// <summary>The full path, on the source whenever the log says which source folder it is in.</summary>
        public string Path { get; set; }

        /// <summary>True when robocopy could not process a folder; Path then ends with a backslash.</summary>
        public bool IsDirectory { get; set; }

        public int ErrorCode { get; set; }

        /// <summary>The Windows message, in the language of this PC.</summary>
        public string Reason { get; set; }

        public int Tries { get; set; }

        /// <summary>True once robocopy has used up its retries. False while it may still succeed.</summary>
        public bool GaveUp { get; set; }

        /// <summary>A few words for the chart. The full message is in <see cref="Reason"/>.</summary>
        public string Cause
        {
            get
            {
                switch (ErrorCode)
                {
                    case 2:
                    case 3: return "Not found";
                    case 5: return "Access denied";
                    case 32:
                    case 33: return "File in use";
                    case 39:
                    case 112: return "Disk full";
                    case 123: return "Invalid name";
                    case 206: return "Path too long";
                    case 53:
                    case 59:
                    case 64:
                    case 67:
                    case 121: return "Network problem";
                    case 1326: return "Logon failure";
                    default: return "Error " + ErrorCode.ToString(CultureInfo.InvariantCulture);
                }
            }
        }

        public string ReasonText
        {
            get
            {
                string code = "Error " + ErrorCode.ToString(CultureInfo.InvariantCulture);
                return string.IsNullOrEmpty(Reason) ? code : code + ": " + Reason;
            }
        }

        public FailedFile Clone()
        {
            return (FailedFile)MemberwiseClone();
        }
    }

    /// <summary>What failed in one run of one job. Shown on the Logs tab and on the Dashboard.</summary>
    public class FailureReport
    {
        public FailureReport(string logFile, IList<FailedFile> files, bool active)
        {
            LogFile = logFile;
            Files = files ?? new FailedFile[0];
            Active = active;
        }

        public string LogFile { get; private set; }
        public IList<FailedFile> Files { get; private set; }

        /// <summary>True while the run is still going, so a file not given up on may yet succeed.</summary>
        public bool Active { get; private set; }

        public string StateOf(FailedFile file)
        {
            if (file.GaveUp) return "Gave up";
            return Active ? "Retrying" : "Interrupted";
        }

        /// <summary>One line: how many failed, and in which run.</summary>
        public string Summary(string key)
        {
            string count = Files.Count == 0
                ? "no file failed"
                : Files.Count.ToString("N0", CultureInfo.CurrentCulture) +
                  (Files.Count == 1 ? " item failed" : " items failed");
            return key + ": " + count + (Active ? " so far" : "") + " in " +
                   System.IO.Path.GetFileName(LogFile);
        }

        /// <summary>The list as plain text, one path per line with its reason underneath.</summary>
        public string ToText(string key)
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine(Summary(key));
            foreach (FailedFile file in Files)
            {
                text.Append("  ").AppendLine(file.Path);
                text.Append("      ").Append(file.ReasonText)
                    .Append(" [").Append(StateOf(file)).Append(", tries: ")
                    .Append(file.Tries.ToString(CultureInfo.InvariantCulture)).AppendLine("]");
            }
            return text.ToString();
        }

        public bool SameAs(FailureReport other)
        {
            return other != null && ReferenceEquals(Files, other.Files) && Active == other.Active &&
                   string.Equals(LogFile, other.LogFile, StringComparison.OrdinalIgnoreCase);
        }
    }
}

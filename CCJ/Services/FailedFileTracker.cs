using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using CCJ.Models;

namespace CCJ.Services
{
    /// <summary>
    /// Works out which files failed from the lines of a robocopy log, fed in order. Like
    /// <see cref="RobocopyLogParser"/> it relies on shape only, never on robocopy's translated words:
    ///
    ///     [file line]  locked.bin
    ///     2026/11/18 08:48:18 ERROR 32 (0x00000020) Copying File C:\src\locked.bin
    ///     The process cannot access the file because ...
    ///     Waiting 30 seconds... Retrying...        (a retry follows: the file line comes again)
    ///
    /// When the retries are used up, a blank line takes the place of the "Waiting" line. A retry
    /// that works is followed by the next file with no further error, so an error only counts as
    /// a failure until something else is processed, unless robocopy gave up on it.
    /// </summary>
    public class FailedFileTracker
    {
        private static readonly Regex ErrorShape = new Regex(
            @"^\d{4}/\d{2}/\d{2} \d{2}:\d{2}:\d{2} .*?(\d+) \(0x[0-9A-Fa-f]+\) (.*)$", RegexOptions.Compiled);

        private static readonly Regex PathShape = new Regex(
            @"(?:[A-Za-z]:\\|\\\\).*$", RegexOptions.Compiled);

        private readonly List<FailedFile> _failed = new List<FailedFile>();
        private FailedFile _pending;
        private string _directory;
        private string _currentName;
        private int _linesAfterError = -1;
        private IList<FailedFile> _snapshot = new FailedFile[0];
        private bool _changed;

        /// <summary>True when the newest file line was followed by an error, so it is not copied (yet).</summary>
        public bool CurrentFileFailed { get; private set; }

        public void Add(string raw, ParsedLogLine line)
        {
            if (line.Kind == LogLineKind.Error)
            {
                AddError(raw);
                return;
            }

            if (line.Kind == LogLineKind.Other)
            {
                AddOther(raw);
                return;
            }

            _linesAfterError = -1;

            if (line.Kind == LogLineKind.File)
            {
                string path = _directory == null ? null : _directory + line.Name;
                bool retry = _pending != null && !_pending.GaveUp && !_pending.IsDirectory &&
                             (path != null ? SamePath(_pending.Path, path) : EndsWithName(_pending.Path, line.Name));
                if (!retry) Settle();
                _currentName = line.Name;
                CurrentFileFailed = false;
                return;
            }

            Settle();
            if (line.Kind == LogLineKind.Directory && !line.IsExtra)
            {
                _directory = line.Name;
                _currentName = null;
                CurrentFileFailed = false;
            }
        }

        private void AddError(string raw)
        {
            Match match = ErrorShape.Match(raw);
            if (!match.Success) return;

            string rest = match.Groups[2].Value;
            Match found = PathShape.Match(rest);
            string path = found.Success ? found.Value.Trim() : rest.Trim();

            // Some errors name the destination copy. The source path is the one worth listing.
            if (_currentName != null && EndsWithName(path, _currentName))
            {
                CurrentFileFailed = true;
                if (_directory != null) path = _directory + _currentName;
            }

            if (_pending == null || _pending.GaveUp || !SamePath(_pending.Path, path))
            {
                Settle();
                _pending = new FailedFile();
                _pending.Path = path;
                _pending.IsDirectory = path.EndsWith("\\", StringComparison.Ordinal);
            }

            int code;
            int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out code);
            _pending.ErrorCode = code;
            _pending.Reason = "";
            _pending.Tries++;
            _linesAfterError = 0;
            _changed = true;
        }

        private void AddOther(string raw)
        {
            string text = (raw ?? "").Trim();

            // The rule above the summary: robocopy is done, so a last retry that is still open worked.
            if (text.StartsWith("----------", StringComparison.Ordinal))
            {
                _linesAfterError = -1;
                Settle();
                return;
            }

            if (_linesAfterError < 0 || _pending == null) return;

            if (_linesAfterError == 0 && text.Length > 0)
            {
                _pending.Reason = text;
                _linesAfterError = 1;
            }
            else
            {
                _pending.GaveUp = text.Length == 0;
                _linesAfterError = -1;
            }
            _changed = true;
        }

        /// <summary>Something else is being processed: the open item either failed for good or recovered.</summary>
        private void Settle()
        {
            if (_pending == null) return;
            if (_pending.GaveUp) _failed.Add(_pending);
            _pending = null;
            _changed = true;
        }

        /// <summary>The failures so far. The same list is returned until something changes.</summary>
        public IList<FailedFile> Snapshot()
        {
            if (_changed)
            {
                List<FailedFile> copy = new List<FailedFile>(_failed);
                if (_pending != null) copy.Add(_pending.Clone());
                _snapshot = copy.AsReadOnly();
                _changed = false;
            }
            return _snapshot;
        }

        private static bool SamePath(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static bool EndsWithName(string path, string name)
        {
            return path.EndsWith("\\" + name, StringComparison.OrdinalIgnoreCase);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using CCJ.Models;

namespace CCJ.Forms
{
    /// <summary>
    /// How many files failed for each cause, as horizontal bars, largest first. One measure, so
    /// one colour; the cause and the count are written beside each bar.
    /// </summary>
    public class FailureCauseChart : Control
    {
        private const int RowHeight = 24;
        private const int BarHeight = 12;

        private List<KeyValuePair<string, int>> _causes = new List<KeyValuePair<string, int>>();

        public FailureCauseChart()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        public void SetFiles(IEnumerable<FailedFile> files)
        {
            _causes = Count(files);

            List<string> spoken = new List<string>();
            foreach (KeyValuePair<string, int> cause in _causes) spoken.Add(cause.Key + ": " + cause.Value);
            this.AccessibleName = "Failed files by cause. " + string.Join(", ", spoken.ToArray());
            Invalidate();
        }

        public static List<KeyValuePair<string, int>> Count(IEnumerable<FailedFile> files)
        {
            Dictionary<string, int> counts = new Dictionary<string, int>();
            foreach (FailedFile file in files)
            {
                int n;
                counts.TryGetValue(file.Cause, out n);
                counts[file.Cause] = n + 1;
            }

            List<KeyValuePair<string, int>> sorted = new List<KeyValuePair<string, int>>(counts);
            sorted.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b)
            {
                int byCount = b.Value.CompareTo(a.Value);
                return byCount != 0 ? byCount : string.CompareOrdinal(a.Key, b.Key);
            });
            return sorted;
        }

        /// <summary>Folds what does not fit into one last "Other" row, so nothing is left out silently.</summary>
        public static List<KeyValuePair<string, int>> Fit(List<KeyValuePair<string, int>> causes, int rows)
        {
            if (rows < 1) rows = 1;
            if (causes.Count <= rows) return causes;

            List<KeyValuePair<string, int>> shown = causes.GetRange(0, rows - 1);
            int rest = 0;
            for (int i = rows - 1; i < causes.Count; i++) rest += causes[i].Value;
            shown.Add(new KeyValuePair<string, int>("Other", rest));
            return shown;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_causes.Count == 0) return;

            List<KeyValuePair<string, int>> shown = Fit(_causes, this.Height / RowHeight);
            int max = 1;
            int labelWidth = 0;
            int countWidth = 0;
            foreach (KeyValuePair<string, int> cause in shown)
            {
                max = Math.Max(max, cause.Value);
                labelWidth = Math.Max(labelWidth, TextRenderer.MeasureText(e.Graphics, cause.Key, this.Font).Width);
                countWidth = Math.Max(countWidth, TextRenderer.MeasureText(e.Graphics, Number(cause.Value), this.Font).Width);
            }

            int left = labelWidth + 4;
            int room = Math.Max(4, this.Width - left - countWidth - 8);
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

            using (SolidBrush bar = new SolidBrush(Theme.FailureBar))
            using (Pen axis = new Pen(Theme.Border))
            {
                for (int i = 0; i < shown.Count; i++)
                {
                    int top = i * RowHeight;
                    int width = Math.Max(3, (int)Math.Round(room * (shown[i].Value / (double)max)));

                    TextRenderer.DrawText(e.Graphics, shown[i].Key, this.Font,
                        new Rectangle(0, top, labelWidth, RowHeight), Theme.Text, flags | TextFormatFlags.Left);
                    e.Graphics.FillRectangle(bar, left, top + (RowHeight - BarHeight) / 2, width, BarHeight);
                    TextRenderer.DrawText(e.Graphics, Number(shown[i].Value), this.Font,
                        new Rectangle(left + width + 2, top, countWidth + 4, RowHeight), Theme.Text, flags | TextFormatFlags.Left);
                }
                e.Graphics.DrawLine(axis, left - 1, 0, left - 1, shown.Count * RowHeight);
            }
        }

        private static string Number(int value)
        {
            return value.ToString("N0", CultureInfo.CurrentCulture);
        }
    }
}

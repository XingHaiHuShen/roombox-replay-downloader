using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace RoomboxDownloader
{
    public sealed partial class MainForm
    {
        internal static readonly Size DesignSize = new(1120, 782);

        private Label Caption(string text, float size = 9.5f, bool bold = false)
            => new() { Text = text, Dock = DockStyle.Fill, Margin = Padding.Empty, ForeColor = muted,
                Font = new Font(Font.FontFamily, size, bold ? FontStyle.Bold : FontStyle.Regular), TextAlign = ContentAlignment.MiddleLeft };
        private static TableLayoutPanel Rows(params float[] heights)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = Padding.Empty, ColumnCount = 1, RowCount = heights.Length };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (float height in heights) panel.RowStyles.Add(new RowStyle(height < 0 ? SizeType.Percent : SizeType.Absolute, height < 0 ? 100 : height));
            return panel;
        }
        private CardPanel TextField(TextBox box, bool readOnly = false)
        {
            var panel = new CardPanel { Soft = true, Dock = DockStyle.Fill, Margin = new Padding(0, 1, 0, 1), Padding = new Padding(11, 8, 11, 4), BackColor = readOnly ? Color.FromArgb(249, 251, 250) : Color.White };
            box.BorderStyle = BorderStyle.None; box.Dock = DockStyle.Top; box.Margin = Padding.Empty;
            box.ReadOnly = readOnly; box.BackColor = panel.BackColor; box.ForeColor = ink;
            panel.Controls.Add(box); return panel;
        }
        private void ButtonLook(Button button, string label, string glyph, int width, bool primary = false, bool quiet = false)
        {
            StyleButton(button, label, primary, width);
            if (button is StudioButton styled) { styled.Glyph = glyph; styled.Quiet = quiet; }
        }

        private void BuildInterface()
        {
            Text = "云教室回放下载器"; Font = new Font("Microsoft YaHei UI", 9.5F); ForeColor = ink;
            BackColor = StudioTheme.Canvas; ClientSize = DesignSize; MinimumSize = new Size(1056, 760);
            StartPosition = FormStartPosition.CenterScreen; Icon = IconArtwork.CreateIcon();
            var root = Rows(80, -1, 236, 26); root.Padding = new Padding(24, 16, 24, 8); Controls.Add(root);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 4, RowCount = 1 };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62)); header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 182)); header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128));
            header.Controls.Add(new BrandMark { Size = new Size(48, 48), Margin = new Padding(0, 4, 0, 0) }, 0, 0);
            var heading = Rows(42, 24); heading.Margin = new Padding(0, 0, 0, 10);
            var title = Caption("课程下载与字幕", 20, true); title.ForeColor = ink; heading.Controls.Add(title, 0, 0);
            heading.Controls.Add(Caption("把课堂带走，让知识留下。", 9), 0, 1); header.Controls.Add(heading, 1, 0);
            var badge = Caption("●  自动识别 · 后台处理", 9); badge.ForeColor = StudioTheme.Accent;
            badge.Margin = new Padding(0, 9, 12, 25); badge.TextAlign = ContentAlignment.MiddleRight; header.Controls.Add(badge, 2, 0);
            ButtonLook(minimize, "收起到托盘", "tray", 128, quiet: true); minimize.Margin = new Padding(0, 8, 0, 0); header.Controls.Add(minimize, 3, 0);
            root.Controls.Add(header, 0, 0);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 292));
            var listCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 8), Margin = new Padding(0, 0, 16, 0) };
            var list = Rows(34, 46, -1, 38); listCard.Controls.Add(list);
            var listTitle = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
            listTitle.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); listTitle.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            var listHeading = Caption("课程列表", 12, true); listHeading.ForeColor = ink; listTitle.Controls.Add(listHeading, 0, 0);
            queueCount.Dock = DockStyle.Fill; queueCount.ForeColor = muted; queueCount.TextAlign = ContentAlignment.MiddleRight; queueCount.Margin = Padding.Empty; listTitle.Controls.Add(queueCount, 1, 0); list.Controls.Add(listTitle, 0, 0);
            var toolbar = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144));
            var leftTools = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
            ButtonLook(scan, "重新识别", "refresh", 112); ButtonLook(import, "导入本地视频", "import", 142);
            leftTools.Controls.AddRange(new Control[] { scan, import }); toolbar.Controls.Add(leftTools, 0, 0);
            history.DropDownStyle = ComboBoxStyle.DropDownList; history.Dock = DockStyle.Top; history.Margin = new Padding(0, 5, 0, 0); history.FlatStyle = FlatStyle.Flat;
            history.Items.AddRange(new object[] { "最近 30 分钟", "今天播放", "所有播放记录" }); history.SelectedIndex = 0;
            toolbar.Controls.Add(history, 1, 0); list.Controls.Add(toolbar, 0, 1);
            ConfigureGrid(); list.Controls.Add(grid, 0, 2);
            var selectionTools = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0), ColumnCount = 2, RowCount = 1 };
            selectionTools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); selectionTools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            var selectionButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
            ButtonLook(all, "全选", null, 54, quiet: true); ButtonLook(none, "全不选", null, 70, quiet: true); ButtonLook(remove, "移除勾选项", null, 108, quiet: true);
            ((StudioButton)remove).Danger = true;
            foreach (var b in new[] { all, none, remove }) b.Height = 32;
            selectionButtons.Controls.AddRange(new Control[] { all, none, remove }); selectionTools.Controls.Add(selectionButtons, 0, 0);
            selectedCount.Dock = DockStyle.Fill; selectedCount.ForeColor = StudioTheme.Accent; selectedCount.TextAlign = ContentAlignment.MiddleRight; selectedCount.Margin = Padding.Empty;
            selectionTools.Controls.Add(selectedCount, 1, 0); list.Controls.Add(selectionTools, 0, 3);
            body.Controls.Add(listCard, 0, 0);

            var detailCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 12, 18, 12), Margin = Padding.Empty };
            var detail = Rows(34, 86, 30, 38, 26, 40, 30, 24, -1); detailCard.Controls.Add(detail);
            var detailTitle = Caption("预览与命名", 12, true); detailTitle.ForeColor = ink; detail.Controls.Add(detailTitle, 0, 0);
            var artwork = new PreviewArtwork { Dock = DockStyle.Fill, Margin = Padding.Empty }; detail.Controls.Add(artwork, 0, 1);
            detail.Controls.Add(Caption("视频名称", 9), 0, 2); videoName.MaxLength = 184; detail.Controls.Add(TextField(videoName), 0, 3);
            detail.Controls.Add(Caption("自动补全 .mp4；字幕会同步改名", 8.5f), 0, 4);
            var detailButtons = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
            detailButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54)); detailButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
            ButtonLook(preview, "预览 10 秒", "play", 136); ButtonLook(rename, "重命名", "edit", 112);
            preview.Dock = rename.Dock = DockStyle.Fill; preview.Margin = new Padding(0, 0, 8, 4); rename.Margin = new Padding(0, 0, 0, 4);
            detailButtons.Controls.Add(preview, 0, 0); detailButtons.Controls.Add(rename, 1, 0); detail.Controls.Add(detailButtons, 0, 5);
            replayTime.Dock = DockStyle.Fill; replayTime.Margin = Padding.Empty; replayTime.ForeColor = muted; replayTime.Font = new Font(Font.FontFamily, 8.5f); replayTime.TextAlign = ContentAlignment.BottomLeft; replayTime.AutoEllipsis = true; detail.Controls.Add(replayTime, 0, 6);
            replayName.Dock = DockStyle.Fill; replayName.Margin = Padding.Empty; replayName.ForeColor = muted; replayName.Font = new Font(Font.FontFamily, 8); replayName.TextAlign = ContentAlignment.MiddleLeft; replayName.AutoEllipsis = true; detail.Controls.Add(replayName, 0, 7);
            body.Controls.Add(detailCard, 1, 0); root.Controls.Add(body, 0, 1);

            var workCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 10, 16, 10), Margin = new Padding(0, 14, 0, 0) };
            var work = Rows(38, 42, 30, 25, 7, 10, -1); workCard.Controls.Add(work);
            var save = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            save.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70)); save.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            save.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114)); save.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            save.Controls.Add(Caption("视频目录", 9), 0, 0); destination.Text = LoadDirectory();
            var field = TextField(destination, true); field.Margin = new Padding(0, 0, 12, 0); save.Controls.Add(field, 1, 0);
            ButtonLook(browse, "选择目录", "folder", 106); ButtonLook(folder, "打开目录", null, 110, quiet: true);
            save.Controls.Add(browse, 2, 0); save.Controls.Add(folder, 3, 0); work.Controls.Add(save, 0, 0);
            var subtitleSave = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = new Padding(0, 4, 0, 0) };
            subtitleSave.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70)); subtitleSave.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            subtitleSave.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114)); subtitleSave.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            subtitleSave.Controls.Add(Caption("SRT 字幕", 9), 0, 0); subtitleDestination.Text = PortableStorage.LoadSubtitleDirectory();
            var subtitleField = TextField(subtitleDestination, true); subtitleField.Margin = new Padding(0, 0, 12, 0); subtitleSave.Controls.Add(subtitleField, 1, 0);
            ButtonLook(browseSubtitles, "选择目录", "folder", 106); ButtonLook(openSubtitles, "打开目录", null, 110, quiet: true);
            subtitleSave.Controls.Add(browseSubtitles, 2, 0); subtitleSave.Controls.Add(openSubtitles, 3, 0); work.Controls.Add(subtitleSave, 0, 1);
            autoSubtitles.Text = "自动生成字幕并烧录视频    ·    完成后保留同名 MP4 + SRT"; autoSubtitles.Dock = DockStyle.Fill; autoSubtitles.Checked = true;
            autoSubtitles.ForeColor = muted; autoSubtitles.Margin = new Padding(70, 5, 0, 0); work.Controls.Add(autoSubtitles, 0, 2);
            status.Text = "依次播放课程 10～30 秒，勾选后即可开始。"; status.Dock = DockStyle.Fill; status.Margin = Padding.Empty; status.AutoEllipsis = true; status.TextAlign = ContentAlignment.MiddleLeft;
            work.Controls.Add(status, 0, 3); bar.Dock = DockStyle.Fill; bar.Maximum = 1000; bar.Margin = Padding.Empty; work.Controls.Add(bar, 0, 4);
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 518)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var actionButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            ButtonLook(start, "开始勾选任务", "play", 164, primary: true); ButtonLook(pause, "暂停", "pause", 86);
            ButtonLook(cancelButton, "取消当前", "cancel", 112); ButtonLook(subtitleButton, "仅处理字幕", "subtitle", 124, quiet: true);
            ((StudioButton)cancelButton).Danger = true;
            actionButtons.Controls.AddRange(new Control[] { start, pause, cancelButton, subtitleButton }); actions.Controls.Add(actionButtons, 0, 0);
            transfer.Dock = DockStyle.Fill; transfer.AutoEllipsis = true; transfer.Margin = new Padding(8, 0, 0, 0); transfer.ForeColor = muted; transfer.Font = new Font(Font.FontFamily, 8.5f); transfer.TextAlign = ContentAlignment.MiddleRight;
            transfer.Text = "准备就绪"; actions.Controls.Add(transfer, 1, 0); work.Controls.Add(actions, 0, 6); root.Controls.Add(workCard, 0, 2);
            var footnote = Caption("暂停保留进度 · 取消清理未完成片段 · 关闭窗口后在托盘继续运行", 8); footnote.TextAlign = ContentAlignment.BottomLeft; root.Controls.Add(footnote, 0, 3);

            idleButtons.AddRange(new[] { import, all, none, remove });
            status.TextChanged += (s, e) => tips.SetToolTip(status, status.Text);
            tips.SetToolTip(cancelButton, "取消当前项并删除其未完成的下载；批量队列继续下一项。已完成的视频不会删除。");
            tips.SetToolTip(rename, "将选中视频及同名 SRT 一起重命名，不会覆盖已有文件。");
            tips.SetToolTip(history, "控制新识别记录的时间范围；已加入队列的课程不会自动移除。");
            tips.SetToolTip(videoName, "下载前直接编辑名称；下载后点击重命名，将视频与字幕一起改名。");
            tips.SetToolTip(subtitleDestination, "SRT 独立保存目录，会自动记住；已有文件不会因修改此目录而自动搬动。处理已有视频时可复用原字幕。");
            grid.CellToolTipTextNeeded += (s, e) => { if (e.RowIndex >= 0 && grid.Rows[e.RowIndex].DataBoundItem is CourseJob job) e.ToolTipText = job.LastError ?? job.RecordingFile; };
            jobs.ListChanged += (s, e) => { queueCount.Text = jobs.Count + " 节课程"; selectedCount.Text = "已勾选 " + jobs.Count(x => x.Selected) + " 节"; grid.Invalidate(); };
            Shown += (s, e) => { using var g = CreateGraphics(); ScaleGridColumns(g.DpiX / 96F); };
            FillSingleRows(root);
        }

        private static void FillSingleRows(Control parent)
        {
            // An implicit AutoSize row can keep a nested panel's default 100 px
            // preferred height and push controls out of its fixed-height parent.
            if (parent is TableLayoutPanel table && table.RowCount == 1 && table.RowStyles.Count == 0)
                table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foreach (Control child in parent.Controls) FillSingleRows(child);
        }

        private void ConfigureGrid()
        {
            grid.Dock = DockStyle.Fill; grid.Margin = Padding.Empty; grid.BackgroundColor = Color.White; grid.BorderStyle = BorderStyle.None;
            grid.AutoGenerateColumns = false; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false; grid.AllowUserToResizeColumns = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.MultiSelect = false;
            grid.RowHeadersVisible = false; grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None; grid.RowTemplate.Height = 52;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal; grid.GridColor = Color.FromArgb(238, 243, 241);
            grid.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0); grid.DefaultCellStyle.ForeColor = ink; grid.DefaultCellStyle.SelectionForeColor = ink;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(239, 248, 244); grid.DefaultCellStyle.BackColor = Color.White;
            grid.EnableHeadersVisualStyles = false; grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing; grid.ColumnHeadersHeight = 38;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(247, 250, 248); grid.ColumnHeadersDefaultCellStyle.ForeColor = muted;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = grid.ColumnHeadersDefaultCellStyle.BackColor;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font.FontFamily, 9); grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
            grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName = "Selected", HeaderText = "选择", Width = 42 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Number", HeaderText = "序号", Width = 48, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Name", HeaderText = "课程名称 · 可直接编辑", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 160 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Played", HeaderText = "最近播放", Width = 140, ReadOnly = true, Visible = false });
            grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "State", HeaderText = "状态", Width = 88, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Progress", HeaderText = "进度", Width = 108, ReadOnly = true });
            grid.Columns[1].DefaultCellStyle.ForeColor = muted;
            grid.Columns[2].DefaultCellStyle.Font = new Font(Font.FontFamily, 9.5f, FontStyle.Bold);
            grid.Columns[5].DefaultCellStyle.ForeColor = muted;
            foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.DataSource = jobs; grid.CellPainting += PaintCourseCell;
            grid.Paint += (s, e) => {
                if (grid.RowCount != 0) return;
                var box = new Rectangle(0, grid.ColumnHeadersHeight + 16, grid.Width, Math.Max(1, grid.Height - grid.ColumnHeadersHeight - 16));
                TextRenderer.DrawText(e.Graphics, "等待你的第一节课\n\n在云教室播放一小段，课程会自动出现在这里。", Font, box, muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
        }

        private void PaintCourseCell(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || (e.ColumnIndex != 0 && e.ColumnIndex != 4)) return;
            e.PaintBackground(e.ClipBounds, true); var g = e.Graphics; var state = g.Save(); g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = g.DpiX / 96 * Font.Size / 9.5f;
            if (e.ColumnIndex == 0)
            {
                float size = 16 * scale; var box = new RectangleF(e.CellBounds.Left + (e.CellBounds.Width - size) / 2, e.CellBounds.Top + (e.CellBounds.Height - size) / 2, size, size);
                using var shape = StudioTheme.Round(box, 4 * scale);
                bool check = e.Value is bool b && b;
                using var brush = new SolidBrush(check ? StudioTheme.Accent : Color.White); g.FillPath(brush, shape);
                if (check) { using var pen = new Pen(Color.White, 1.8f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }; g.DrawLines(pen, new[] { new PointF(box.X + size * .25f, box.Y + size * .51f), new PointF(box.X + size * .43f, box.Y + size * .69f), new PointF(box.X + size * .76f, box.Y + size * .32f) }); }
                else { using var pen = new Pen(Color.FromArgb(190, 208, 201), scale); g.DrawPath(pen, shape); }
            }
            else
            {
                string text = e.FormattedValue?.ToString() ?? "";
                bool done = text is "已完成" or "已下载", working = text is "下载中" or "转录中" or "后处理中" or "烧录中", error = text is "失败" or "取消失败";
                Color background = error ? Color.FromArgb(253, 237, 233) : working ? Color.FromArgb(255, 246, 222) : done ? StudioTheme.Pale : Color.FromArgb(240, 244, 242);
                Color foreground = error ? Color.FromArgb(174, 78, 64) : working ? Color.FromArgb(156, 113, 34) : done ? StudioTheme.Accent : muted;
                using var font = new Font(Font.FontFamily, Font.Size - .5f);
                int width = Math.Min(e.CellBounds.Width - (int)(8 * scale), TextRenderer.MeasureText(g, text, font).Width + (int)(12 * scale));
                var box = new RectangleF(e.CellBounds.X + 4 * scale, e.CellBounds.Y + (e.CellBounds.Height - 25 * scale) / 2, width, 25 * scale);
                using var shape = StudioTheme.Round(box, 6 * scale); using var brush = new SolidBrush(background); g.FillPath(brush, shape);
                TextRenderer.DrawText(g, text, font, Rectangle.Round(box), foreground, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
            g.Restore(state); e.Handled = true;
        }
    }
}

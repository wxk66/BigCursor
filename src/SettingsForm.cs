using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ShakeCursor
{
    internal sealed class SettingsForm : Form
    {
        internal const string WindowTitle = "BigCursor · 光标放大器";
        internal event Action<Settings> SettingsChanged;
        internal event Action PreviewRequested;
        internal event Action PauseRequested;
        internal event Action ExitRequested;
        private readonly RadioButton always = new RadioButton { Text = "始终启用", AutoSize = true };
        private readonly RadioButton follow = new RadioButton { Text = "跟随指定软件", AutoSize = true };
        private readonly ListBox targets = new ListBox { Dock = DockStyle.Fill, SelectionMode = SelectionMode.MultiExtended, BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false };
        private readonly NumericUpDown scale = new NumericUpDown { Minimum = 1.5M, Maximum = 4M, DecimalPlaces = 1, Increment = 0.5M, Width = 90 };
        private readonly NumericUpDown hold = new NumericUpDown { Minimum = 0.5M, Maximum = 4M, DecimalPlaces = 1, Increment = 0.1M, Width = 90 };
        private readonly ComboBox sensitivity = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
        private readonly CheckBox startup = new CheckBox { Text = "登录 Windows 后自动运行", AutoSize = true };
        private readonly CheckBox exitWhenTargetsClose = new CheckBox { Text = "目标软件全部关闭后退出助手（首次检测到目标后生效）", AutoSize = true };
        private readonly Label status = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(38, 92, 164) };
        private readonly Button pause = MakeButton("暂停效果");
        private bool loading;
        private bool exiting;

        internal SettingsForm(Settings settings)
        {
            Text = WindowTitle;
            Icon = Program.LoadIcon();
            Font = new Font("Microsoft YaHei UI", 10F);
            BackColor = Color.FromArgb(248, 248, 246);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(730, 710);
            MinimumSize = new Size(710, 700);
            StartPosition = FormStartPosition.CenterScreen;
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(26, 16, 26, 12), ColumnCount = 1 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            scroll.Controls.Add(root); Controls.Add(scroll);
            root.Controls.Add(new Label { Text = "晃一下，光标变大。", Font = new Font(Font.FontFamily, 22, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 8) });
            root.Controls.Add(new Label { Text = "快速左右或上下晃动鼠标，光标会暂时变大；停止移动后自动恢复。", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 0, 0, 12) });
            root.Controls.Add(status); status.Height = 28;

            var effect = Section("光标效果");
            var effectsRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Padding = new Padding(0, 6, 0, 4) };
            AddField(effectsRow, "放大倍数", scale, "倍");
            AddField(effectsRow, "停止后保持", hold, "秒");
            AddField(effectsRow, "晃动灵敏度", sensitivity, "");
            sensitivity.Items.AddRange(new object[] { "低 · 用力晃动", "标准", "高 · 轻松触发" });
            var preview = MakeButton("试一下放大"); preview.Click += delegate { if (PreviewRequested != null) PreviewRequested(); };
            preview.Margin = new Padding(0, 20, 0, 0); effectsRow.Controls.Add(preview);
            effect.Controls.Add(effectsRow);
            root.Controls.Add(effect);

            var mode = Section("何时启用");
            var modes = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            always.Margin = new Padding(0, 6, 26, 6); follow.Margin = new Padding(0, 6, 0, 6);
            modes.Controls.Add(always); modes.Controls.Add(follow); mode.Controls.Add(modes);
            mode.Controls.Add(new Label { Text = "跟随模式：任一目标软件运行时启用，全部关闭后停用。", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 3, 0, 10) });
            var targetPanel = new Panel { Height = 80, Dock = DockStyle.Top };
            targetPanel.Controls.Add(targets); mode.Controls.Add(targetPanel);
            var tools = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
            var file = MakeButton("选择 EXE…"); var running = MakeButton("从运行软件添加…"); var remove = MakeButton("移除选中");
            file.Click += delegate { AddFromFile(); }; running.Click += delegate { AddFromRunning(); };
            remove.Click += delegate { foreach (var item in targets.SelectedItems.Cast<object>().ToArray()) targets.Items.Remove(item); Apply(); };
            tools.Controls.Add(file); tools.Controls.Add(running); tools.Controls.Add(remove); mode.Controls.Add(tools);
            var add = MakeButton("手动添加…"); tools.Controls.Add(add);
            add.Click += delegate
            {
                using (var dialog = new Form { Text = "添加进程名", ClientSize = new Size(340, 116), Font = Font, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
                {
                    var hint = new Label { Text = "填写进程名，例如 Photoshop.exe", AutoSize = true, Location = new Point(14, 12) };
                    var name = new TextBox { Width = 220, Location = new Point(14, 48) };
                    var ok = new Button { Text = "添加", DialogResult = DialogResult.OK, Location = new Point(246, 45), Size = new Size(80, 30) };
                    dialog.Controls.Add(hint); dialog.Controls.Add(name); dialog.Controls.Add(ok); dialog.AcceptButton = ok;
                    if (dialog.ShowDialog(this) == DialogResult.OK) AddNames(new[] { name.Text });
                }
            };
            mode.Controls.Add(exitWhenTargetsClose);
            mode.Controls.Add(new Label { Text = "例如：Photoshop.exe。按进程名匹配，不会启动或关闭目标软件。", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 5, 0, 0) });
            root.Controls.Add(mode);

            var footer = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Bottom, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.FromArgb(238, 240, 242), Padding = new Padding(26, 12, 12, 12) };
            footer.Controls.Add(startup);
            footer.Controls.Add(new Label { Text = "设置自动保存。关闭窗口后留在托盘，双击托盘图标可重新打开。", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 6, 0, 10) });
            var actions = new FlowLayoutPanel { AutoSize = true };
            var hide = MakeButton("收起到托盘"); var exit = MakeButton("退出程序");
            hide.Click += delegate { Hide(); }; pause.Click += delegate { if (PauseRequested != null) PauseRequested(); };
            exit.Click += delegate { if (ExitRequested != null) ExitRequested(); };
            actions.Controls.Add(hide); actions.Controls.Add(pause); actions.Controls.Add(exit); footer.Controls.Add(actions);
            // 操作区固定在底部，小屏幕滚动设置时也可以随时暂停或退出。
            Controls.Add(footer);

            loading = true;
            always.Checked = !settings.FollowApps; follow.Checked = settings.FollowApps;
            scale.Value = (decimal)settings.Scale; hold.Value = settings.HoldMilliseconds / 1000M; sensitivity.SelectedIndex = settings.Sensitivity;
            targets.Items.AddRange(settings.Targets.Select(n => (object)(n + ".exe")).ToArray());
            exitWhenTargetsClose.Checked = settings.ExitWhenTargetsClose; exitWhenTargetsClose.Enabled = settings.FollowApps;
            startup.Checked = StartupSetting.Enabled;
            loading = false;
            always.CheckedChanged += delegate { if (always.Checked) { exitWhenTargetsClose.Enabled = false; Apply(); } };
            follow.CheckedChanged += delegate { if (follow.Checked) { exitWhenTargetsClose.Enabled = true; Apply(); } };
            scale.ValueChanged += delegate { Apply(); }; hold.ValueChanged += delegate { Apply(); }; sensitivity.SelectedIndexChanged += delegate { Apply(); };
            exitWhenTargetsClose.CheckedChanged += delegate { Apply(); };
            startup.CheckedChanged += delegate
            {
                if (loading) return;
                try { StartupSetting.Set(startup.Checked); }
                catch (Exception ex) { loading = true; startup.Checked = StartupSetting.Enabled; loading = false; ShowError(ex); }
            };
        }
        // 不把自己列成跟随目标，避免改名后把新 EXE 误加进去形成自触发。
        internal static bool IsSelf(string name)
        {
            string self = System.IO.Path.GetFileNameWithoutExtension(Application.ExecutablePath);
            return name.Equals(self, StringComparison.OrdinalIgnoreCase) || name.Equals("ShakeCursor", StringComparison.OrdinalIgnoreCase);
        }
        private static Button MakeButton(string text)
        {
            return new Button { Text = text, AutoSize = true, MinimumSize = new Size(106, 34), FlatStyle = FlatStyle.Flat, BackColor = Color.White, Margin = new Padding(0, 3, 8, 3), Padding = new Padding(6, 2, 6, 2) };
        }
        private static FlowLayoutPanel Section(string title)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 10, 0, 0), Padding = new Padding(0) };
            panel.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font("Microsoft YaHei UI", 11, FontStyle.Bold), Margin = new Padding(0, 0, 0, 6) });
            return panel;
        }
        private static void AddField(FlowLayoutPanel parent, string title, Control field, string unit)
        {
            var group = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 26, 0) };
            group.Controls.Add(new Label { Text = title + (unit.Length > 0 ? "（" + unit + "）" : ""), AutoSize = true }); group.Controls.Add(field); parent.Controls.Add(group);
        }
        private void AddFromFile()
        {
            using (var dialog = new OpenFileDialog { Title = "选择要跟随的软件", Filter = "应用程序 (*.exe)|*.exe", Multiselect = true })
                if (dialog.ShowDialog(this) == DialogResult.OK) AddNames(dialog.FileNames);
        }
        private void AddFromRunning()
        {
            using (var picker = new ProcessPicker()) if (picker.ShowDialog(this) == DialogResult.OK) AddNames(picker.SelectedNames);
        }
        private void AddNames(IEnumerable<string> names)
        {
            bool added = false;
            foreach (string raw in names)
            {
                string name = AppMonitor.NormalizeName(raw);
                if (name.Length == 0 || IsSelf(name)) continue;
                if (!targets.Items.Cast<string>().Any(n => String.Equals(AppMonitor.NormalizeName(n), name, StringComparison.OrdinalIgnoreCase))) { targets.Items.Add(name + ".exe"); added = true; }
            }
            if (added) Apply();
        }
        private void Apply()
        {
            if (loading) return;
            var settings = new Settings { FollowApps = follow.Checked, ExitWhenTargetsClose = exitWhenTargetsClose.Checked, Scale = (double)scale.Value, HoldMilliseconds = (int)(hold.Value * 1000), Sensitivity = sensitivity.SelectedIndex, Targets = targets.Items.Cast<string>().Select(AppMonitor.NormalizeName).ToList() };
            try { settings.Save(); if (SettingsChanged != null) SettingsChanged(settings); }
            catch (Exception ex) { ShowError(ex); }
        }
        internal void UpdateStatus(string message, bool paused) { status.Text = message; pause.Text = paused ? "恢复效果" : "暂停效果"; }
        internal void Reveal() { Show(); WindowState = FormWindowState.Normal; Activate(); }
        internal void Shutdown() { exiting = true; Close(); }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }
        protected override void WndProc(ref Message m) { if ((uint)m.Msg == Native.ShowSettingsMessage) Reveal(); base.WndProc(ref m); }
        internal void ShowError(Exception ex) { Program.Log(ex); MessageBox.Show(this, ex.Message, "光标助手", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    internal sealed class ProcessPicker : Form
    {
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, SelectionMode = SelectionMode.MultiExtended };
        internal IEnumerable<string> SelectedNames { get { return list.SelectedItems.Cast<string>().ToArray(); } }
        internal ProcessPicker()
        {
            Text = "选择正在运行的软件"; Font = new Font("Microsoft YaHei UI", 10); ClientSize = new Size(420, 440); StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.Dpi;
            var search = new TextBox { Dock = DockStyle.Top }; var add = new Button { Text = "添加选中软件", Dock = DockStyle.Bottom, Height = 40, DialogResult = DialogResult.OK };
            Controls.Add(list); Controls.Add(search); Controls.Add(add); AcceptButton = add;
            var names = AppMonitor.ListRunning().Where(n => !SettingsForm.IsSelf(n)).Select(n => n + ".exe").ToArray();
            list.Items.AddRange(names);
            search.TextChanged += delegate { list.Items.Clear(); list.Items.AddRange(names.Where(n => n.IndexOf(search.Text, StringComparison.OrdinalIgnoreCase) >= 0).ToArray()); };
        }
    }
}

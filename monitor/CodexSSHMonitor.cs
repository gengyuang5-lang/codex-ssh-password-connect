using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

public sealed class SessionSnapshot
{
    public string statusId { get; set; }
    public string chatLabel { get; set; }
    public string chatLabelSource { get; set; }
    public string authMethod { get; set; }
    public string host { get; set; }
    public string username { get; set; }
    public int port { get; set; }
    public string state { get; set; }
    public long connectedAt { get; set; }
    public long lastActivityAt { get; set; }
    public string lastAction { get; set; }
}

public sealed class PendingSnapshot
{
    public string pendingId { get; set; }
    public string chatLabel { get; set; }
    public string chatLabelSource { get; set; }
    public string authMethod { get; set; }
    public string host { get; set; }
    public string username { get; set; }
    public int port { get; set; }
    public string state { get; set; }
    public long startedAt { get; set; }
}

public sealed class ProcessSnapshot
{
    public int processId { get; set; }
    public string processLabel { get; set; }
    public string clientName { get; set; }
    public string processState { get; set; }
    public long processStartedAt { get; set; }
    public long updatedAt { get; set; }
    public List<SessionSnapshot> sessions { get; set; }
    public List<PendingSnapshot> pendingConnections { get; set; }
}

public sealed class CodexSshMonitorForm : Form
{
    internal const string WindowTitle = "Agent SSH 监测";
    private readonly IList<string> statusDirectories;
    private readonly Dictionary<string, string> labelOverrides = new Dictionary<string, string>();
    private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
    private readonly DataGridView grid = new DataGridView();
    private readonly Label summary = new Label();
    private readonly Label help = new Label();
    private readonly System.Windows.Forms.Timer refreshTimer = new System.Windows.Forms.Timer();

    public CodexSshMonitorForm() : this(GetStatusDirectories())
    {
    }

    internal CodexSshMonitorForm(IList<string> statusDirectories)
    {
        this.statusDirectories = statusDirectories;
        Text = WindowTitle;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(930, 430);
        Size = new Size(1140, 540);
        Font = new Font("Segoe UI", 9F);
        BackColor = Color.FromArgb(248, 250, 252);

        var header = new Panel { Dock = DockStyle.Top, Height = 82, Padding = new Padding(18, 12, 18, 8), BackColor = Color.White };
        summary.Dock = DockStyle.Top;
        summary.Height = 28;
        summary.Font = new Font("Segoe UI Semibold", 13F, FontStyle.Bold);
        summary.Text = "正在读取本机 SSH 状态…";
        help.Dock = DockStyle.Top;
        help.Height = 28;
        help.ForeColor = Color.FromArgb(89, 100, 116);
        help.Text = "显示各 Agent 的本机 SSH 连接和登录状态。";
        header.Controls.Add(help);
        header.Controls.Add(summary);

        grid.Dock = DockStyle.Fill;
        grid.ReadOnly = true;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.BackgroundColor = Color.White;
        grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(240, 244, 249);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(35, 45, 60);
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold);
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(222, 235, 250);
        grid.DefaultCellStyle.SelectionForeColor = Color.FromArgb(25, 35, 50);
        AddColumn("clientName", "Agent / 客户端", 1.5F);
        AddColumn("chatLabel", "会话标题", 2.15F);
        grid.Columns["chatLabel"].HeaderCell.ToolTipText = "显示客户端提供的会话标题；悬停可查看完整标题。";
        AddColumn("host", "服务器", 1.75F);
        AddColumn("username", "用户", 0.95F);
        AddColumn("port", "端口", 0.6F);
        AddColumn("auth", "认证", 0.75F);
        AddColumn("state", "状态", 1.0F);
        AddColumn("connected", "连接时间", 1.2F);
        AddColumn("activity", "最近活动", 1.2F);
        AddColumn("action", "当前/最近操作", 1.35F);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 54, Padding = new Padding(14, 8, 14, 8), BackColor = Color.White };
        var openFolder = new Button { Text = "打开状态目录", Width = 120, Height = 30, Dock = DockStyle.Right, FlatStyle = FlatStyle.System };
        openFolder.Click += (sender, args) =>
        {
            try
            {
                string statusDirectory = statusDirectories[0];
                Directory.CreateDirectory(statusDirectory);
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + statusDirectory + "\"",
                    UseShellExecute = true,
                });
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法打开目录", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        var refresh = new Button { Text = "立即刷新", Width = 100, Height = 30, Dock = DockStyle.Right, FlatStyle = FlatStyle.System };
        refresh.Click += (sender, args) => RefreshStatus();
        footer.Controls.Add(openFolder);
        footer.Controls.Add(refresh);

        Controls.Add(grid);
        Controls.Add(footer);
        Controls.Add(header);

        refreshTimer.Interval = 2000;
        refreshTimer.Tick += (sender, args) => RefreshStatus();
        Shown += (sender, args) =>
        {
            RefreshStatus();
            refreshTimer.Start();
        };
        FormClosed += (sender, args) => refreshTimer.Stop();
    }

    private static IList<string> GetStatusDirectories()
    {
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        var directories = new List<string> { Path.Combine(roaming, "CodexSSH", "status") };
        try
        {
            foreach (string package in Directory.GetDirectories(packages, "OpenAI.Codex_*"))
            {
                // Store-packaged Codex can write through Windows' per-package Roaming cache.
                directories.Add(Path.Combine(package, "LocalCache", "Roaming", "CodexSSH", "status"));
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return directories;
    }

    private void AddColumn(string name, string title, float fillWeight)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = name, HeaderText = title, FillWeight = fillWeight, SortMode = DataGridViewColumnSortMode.NotSortable });
    }

    private static string LocalTime(long timestamp)
    {
        if (timestamp <= 0) return "—";
        try { return DateTimeOffset.FromUnixTimeMilliseconds(timestamp).ToLocalTime().ToString("HH:mm:ss"); }
        catch { return "—"; }
    }

    private static string TranslateState(string state)
    {
        if (state == "busy") return "执行中";
        if (state == "connected") return "已连接";
        if (String.IsNullOrEmpty(state)) return "运行中";
        if (state.Contains("password") || state.Contains("SSH")) return "连接中";
        return state;
    }

    private static string DisplayClient(ProcessSnapshot snapshot, string chatLabelSource)
    {
        if (!String.IsNullOrWhiteSpace(snapshot.clientName)) return snapshot.clientName;
        if (chatLabelSource == "Codex thread metadata" || chatLabelSource == "local history" || chatLabelSource == "history pending")
            return "Codex";
        return "来源未标记";
    }

    private static string DisplayLabel(string chatLabel, string processLabel, int processId)
    {
        if (!String.IsNullOrWhiteSpace(chatLabel)) return chatLabel;
        if (!String.IsNullOrWhiteSpace(processLabel)) return processLabel;
        if (processId > 0)
        {
            string id = processId.ToString("X");
            if (id.Length > 6) id = id.Substring(id.Length - 6);
            return "窗口-" + id.PadLeft(6, '0');
        }
        return "—";
    }

    private static string MakeKey(params string[] parts)
    {
        using (var sha = SHA256.Create())
        {
            byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(String.Join("\u001f", parts)));
            var result = new StringBuilder(bytes.Length * 2);
            foreach (byte value in bytes) result.Append(value.ToString("x2"));
            return result.ToString();
        }
    }

    private static string SessionKey(ProcessSnapshot snapshot, SessionSnapshot session)
    {
        if (!String.IsNullOrWhiteSpace(session.statusId)) return MakeKey("session", session.statusId);
        return MakeKey("legacy-session", snapshot.processId.ToString(), session.host, session.username, session.port.ToString(), session.connectedAt.ToString());
    }

    private static string PendingKey(ProcessSnapshot snapshot, PendingSnapshot pending)
    {
        if (!String.IsNullOrWhiteSpace(pending.pendingId)) return MakeKey("pending", pending.pendingId);
        return MakeKey("legacy-pending", snapshot.processId.ToString(), pending.host, pending.username, pending.port.ToString(), pending.startedAt.ToString());
    }

    private string ResolveLabel(string key, string fallback)
    {
        string custom;
        return labelOverrides.TryGetValue(key, out custom) ? custom : fallback;
    }

    private void LoadLabelOverrides()
    {
        labelOverrides.Clear();
        foreach (string directory in statusDirectories)
        {
            string labelOverridesPath = Path.Combine(Path.GetDirectoryName(directory), "chat-labels.json");
            try
            {
                if (!File.Exists(labelOverridesPath)) continue;
                var loaded = serializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(labelOverridesPath));
                if (loaded == null) continue;
                foreach (var entry in loaded)
                {
                    if (!String.IsNullOrWhiteSpace(entry.Key) && !String.IsNullOrWhiteSpace(entry.Value))
                        labelOverrides[entry.Key] = entry.Value;
                }
            }
            catch
            {
                // A damaged local override file must not prevent the monitor from opening.
            }
        }
    }

    private IEnumerable<ProcessSnapshot> ReadSnapshots(long now)
    {
        DateTime cutoff = DateTimeOffset.FromUnixTimeMilliseconds(now - 15000).UtcDateTime;
        var snapshots = new Dictionary<int, ProcessSnapshot>();
        foreach (string directory in statusDirectories)
        {
            FileInfo[] files;
            try { files = new DirectoryInfo(directory).GetFiles("mcp-*.json"); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (FileInfo file in files)
            {
                if (file.LastWriteTimeUtc < cutoff) continue;
                ProcessSnapshot snapshot;
                try { snapshot = serializer.Deserialize<ProcessSnapshot>(File.ReadAllText(file.FullName)); }
                catch { continue; }
                if (snapshot == null || snapshot.processId <= 0 || snapshot.updatedAt < now - 15000) continue;
                ProcessSnapshot previous;
                if (!snapshots.TryGetValue(snapshot.processId, out previous) || snapshot.updatedAt > previous.updatedAt)
                    snapshots[snapshot.processId] = snapshot;
            }
        }
        return snapshots.Values;
    }

    private static string DisplayAuth(string method)
    {
        return method == "privateKey" ? "本机私钥" : method == "password" ? "密码" : "—";
    }

    private string SessionTitle(ProcessSnapshot snapshot, string key, string chatLabel)
    {
        if (String.Equals(chatLabel, snapshot.clientName, StringComparison.Ordinal)) chatLabel = null;
        return ResolveLabel(key, DisplayLabel(chatLabel, snapshot.processLabel, snapshot.processId));
    }

    private void RefreshStatus()
    {
        var rows = new List<object[]>();
        int liveServers = 0;
        int liveSessions = 0;
        int pendingSessions = 0;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        LoadLabelOverrides();

        foreach (ProcessSnapshot snapshot in ReadSnapshots(now))
        {
            if (snapshot.processState != "running") continue;
            liveServers++;
            foreach (var item in snapshot.pendingConnections ?? new List<PendingSnapshot>())
            {
                if (item == null) continue;
                pendingSessions++;
                rows.Add(new object[] { DisplayClient(snapshot, item.chatLabelSource), SessionTitle(snapshot, PendingKey(snapshot, item), item.chatLabel),
                    item.host, item.username, item.port, DisplayAuth(item.authMethod), "登录/连接中", "—", LocalTime(item.startedAt),
                    item.state == "Waiting for SSH authentication" ? "等待 SSH 认证" : item.state });
            }
            foreach (var item in snapshot.sessions ?? new List<SessionSnapshot>())
            {
                if (item == null) continue;
                liveSessions++;
                rows.Add(new object[] { DisplayClient(snapshot, item.chatLabelSource), SessionTitle(snapshot, SessionKey(snapshot, item), item.chatLabel),
                    item.host, item.username, item.port, DisplayAuth(item.authMethod), TranslateState(item.state), LocalTime(item.connectedAt), LocalTime(item.lastActivityAt), item.lastAction });
            }
        }

        grid.Rows.Clear();
        foreach (var row in rows)
        {
            int rowIndex = grid.Rows.Add(row);
            grid.Rows[rowIndex].Cells["clientName"].ToolTipText = Convert.ToString(row[0]);
            grid.Rows[rowIndex].Cells["chatLabel"].ToolTipText = Convert.ToString(row[1]);
            grid.Rows[rowIndex].Cells["action"].ToolTipText = Convert.ToString(row[9]);
        }
        summary.Text = liveServers > 0
            ? String.Format("SSH 已连接 {0}　·　登录中 {1}　·　本机 MCP 进程 {2}", liveSessions, pendingSessions, liveServers)
            : "等待 Agent 启动本机 SSH MCP 服务";
        help.Text = String.Format("每 2 秒刷新　·　最近更新 {0}　·　显示在线连接和登录中会话", DateTime.Now.ToString("HH:mm:ss"));
    }
}

public static class Program
{
    private const int ShowRestore = 9;

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr FindWindow(string className, string windowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    private static void ActivateExistingWindow()
    {
        IntPtr window = FindWindow(null, CodexSshMonitorForm.WindowTitle);
        if (window == IntPtr.Zero) window = FindWindow(null, "Codex SSH Monitor");
        if (window == IntPtr.Zero) return;
        ShowWindow(window, ShowRestore);
        SetForegroundWindow(window);
    }

    [STAThread]
    public static void Main()
    {
        bool createdNew;
        using (var mutex = new System.Threading.Mutex(true, "Local\\CodexSSHMonitor.SingleInstance", out createdNew))
        {
            if (!createdNew)
            {
                ActivateExistingWindow();
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new CodexSshMonitorForm());
        }
    }
}

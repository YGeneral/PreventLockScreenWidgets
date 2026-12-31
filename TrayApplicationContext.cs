using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace PreventLockScreenWidgets;

/// <summary>
/// 作用：管理无窗口的系统托盘界面，监测空闲时间达到阈值后才启动保活，展示状态并提供模式切换、立即启动、状态查看与安全退出。
/// 作者：破军
/// 创建时间：2026-12-10
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    /// <summary>启动保活前需要连续空闲的秒数，即 5 分钟。</summary>
    private const int InactivityTriggerSeconds = 5 * 60;

    /// <summary>保活服务实例，所有调用均在创建它的 UI 线程上完成。</summary>
    private readonly KeepAwakeService _keepAwakeService;

    /// <summary>系统托盘图标，用于显示状态与接收右键菜单操作。</summary>
    private readonly NotifyIcon _notifyIcon;

    /// <summary>托盘右键菜单容器。</summary>
    private readonly ContextMenuStrip _contextMenu;

    /// <summary>立即开始保活菜单项，仅在非保活状态显示。</summary>
    private readonly ToolStripMenuItem _startNowMenuItem;

    /// <summary>模式切换菜单项，文字随当前模式动态更新。</summary>
    private readonly ToolStripMenuItem _modeMenuItem;

    /// <summary>每秒触发的状态检查与倒计时定时器。</summary>
    private readonly Timer _stateTimer;

    /// <summary>用户设置的保活总秒数。</summary>
    private readonly int _durationSeconds;

    /// <summary>保活结束后的软件行为。</summary>
    private readonly EndAction _endAction;

    /// <summary>当前运行状态。</summary>
    private RunState _state;

    /// <summary>当前剩余保活秒数，仅在保活状态有效。</summary>
    private int _remainingSeconds;

    /// <summary>标识是否正在退出，避免重复触发退出流程。</summary>
    private bool _exiting;

    /// <summary>标识资源是否已释放，避免重复释放托盘资源与保活状态。</summary>
    private bool _released;

    /// <summary>托盘上下文的运行状态。</summary>
    private enum RunState
    {
        /// <summary>已启动但尚未达到空闲阈值，未进入保活。</summary>
        WaitingForInactivity,

        /// <summary>正在保活并执行倒计时。</summary>
        Active,

        /// <summary>保活已停止，软件继续在托盘运行。</summary>
        Stopped
    }

    /// <summary>
    /// 初始化托盘上下文，进入空闲等待状态并开始监测。
    /// </summary>
    /// <param name="durationMinutes">用户设置的保活总时长，单位为分钟。</param>
    /// <param name="heartbeatEnabled">保活启动时使用的模式。</param>
    /// <param name="endAction">保活结束后的软件行为。</param>
    public TrayApplicationContext(int durationMinutes, bool heartbeatEnabled, EndAction endAction)
    {
        _durationSeconds = durationMinutes * 60;
        _endAction = endAction;
        _state = RunState.WaitingForInactivity;

        _keepAwakeService = new KeepAwakeService();
        _keepAwakeService.SetHeartbeatEnabled(heartbeatEnabled);

        _startNowMenuItem = new ToolStripMenuItem("立即开始保活");
        _startNowMenuItem.Click += OnStartNowClick;
        _modeMenuItem = new ToolStripMenuItem();
        _modeMenuItem.Click += OnToggleModeClick;

        ToolStripMenuItem statusMenuItem = new("查看状态");
        statusMenuItem.Click += OnShowStatusClick;
        ToolStripMenuItem exitMenuItem = new("退出");
        exitMenuItem.Click += OnExitClick;

        _contextMenu = new ContextMenuStrip();
        BuildMenu(statusMenuItem, exitMenuItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Visible = true,
            ContextMenuStrip = _contextMenu
        };
        _notifyIcon.DoubleClick += OnNotifyIconDoubleClick;

        _stateTimer = new Timer
        {
            Interval = 1000
        };
        _stateTimer.Tick += OnStateTimerTick;

        Application.ApplicationExit += OnApplicationExit;

        UpdateUI();
        _stateTimer.Start();
        _notifyIcon.ShowBalloonTip(4000, "防锁屏小工具",
            "已启动，等待电脑连续空闲 5 分钟后自动开始保活。", ToolTipIcon.Info);
        Trace.TraceInformation("托盘上下文已启动：时长 {0} 分钟，心跳 {1}，结束行为 {2}。",
            durationMinutes, heartbeatEnabled, endAction);
    }

    /// <summary>
    /// 组装托盘右键菜单项。
    /// </summary>
    /// <param name="statusMenuItem">查看状态菜单项。</param>
    /// <param name="exitMenuItem">退出菜单项。</param>
    private void BuildMenu(ToolStripMenuItem statusMenuItem, ToolStripMenuItem exitMenuItem)
    {
        _contextMenu.Items.AddRange(
        [
            _startNowMenuItem,
            new ToolStripSeparator(),
            _modeMenuItem,
            statusMenuItem,
            new ToolStripSeparator(),
            exitMenuItem
        ]);
    }

    /// <summary>
    /// 每秒状态回调：等待状态检查空闲阈值，保活状态执行倒计时。
    /// </summary>
    /// <param name="sender">事件发送者，未使用。</param>
    /// <param name="e">事件参数，未使用。</param>
    private void OnStateTimerTick(object? sender, EventArgs e)
    {
        if (_exiting)
        {
            return;
        }

        if (_state == RunState.WaitingForInactivity)
        {
            UpdateUI();
            if (_keepAwakeService.GetIdleSeconds() >= InactivityTriggerSeconds)
            {
                BeginKeepAwake();
            }

            return;
        }

        if (_state == RunState.Active)
        {
            _remainingSeconds = Math.Max(0, _remainingSeconds - 1);
            UpdateUI();
            if (_remainingSeconds == 0)
            {
                CompleteKeepAwake();
            }

            return;
        }

        UpdateUI();
    }

    /// <summary>
    /// 开始保活：声明执行状态、重置倒计时并提示用户。
    /// 启动失败时记录日志并通过气泡提示，随后安全退出。
    /// </summary>
    private void BeginKeepAwake()
    {
        try
        {
            _keepAwakeService.Start();
        }
        catch (InvalidOperationException exception)
        {
            Trace.TraceError("启动保活失败：{0}", exception);
            _notifyIcon.ShowBalloonTip(5000, "防锁屏小工具", "启动保活失败，软件将退出。", ToolTipIcon.Error);
            ExitGracefully();
            return;
        }

        _state = RunState.Active;
        _remainingSeconds = _durationSeconds;
        UpdateUI();
        _notifyIcon.ShowBalloonTip(4000, "防锁屏小工具",
            "检测到电脑已空闲 5 分钟，保活已自动启动。", ToolTipIcon.Info);
        Trace.TraceInformation("空闲达到阈值，保活已启动，时长 {0} 秒。", _durationSeconds);
    }

    /// <summary>
    /// 保活到时：先停止保活，再按用户选择关闭软件或仅停止保活。
    /// </summary>
    private void CompleteKeepAwake()
    {
        _keepAwakeService.Stop();
        Trace.TraceInformation("保活时长已到，已停止保活。结束行为={0}。", _endAction);

        if (_endAction == EndAction.CloseApplication)
        {
            ExitGracefully();
            return;
        }

        _state = RunState.Stopped;
        UpdateUI();
        _notifyIcon.ShowBalloonTip(4000, "防锁屏小工具",
            "保活已停止，软件继续在托盘运行。", ToolTipIcon.Info);
    }

    /// <summary>
    /// 立即开始保活菜单回调：跳过空闲等待直接开始，便于用户主动触发。
    /// </summary>
    /// <param name="sender">事件发送者，未使用。</param>
    /// <param name="e">事件参数，未使用。</param>
    private void OnStartNowClick(object? sender, EventArgs e)
    {
        if (_state != RunState.Active)
        {
            BeginKeepAwake();
        }
    }

    /// <summary>
    /// 模式切换菜单回调：在纯被动与零位移心跳之间切换，并刷新托盘界面。
    /// </summary>
    /// <param name="sender">事件发送者，未使用。</param>
    /// <param name="e">事件参数，未使用。</param>
    private void OnToggleModeClick(object? sender, EventArgs e)
    {
        bool enableHeartbeat = !_keepAwakeService.IsHeartbeatEnabled;
        _keepAwakeService.SetHeartbeatEnabled(enableHeartbeat);
        UpdateUI();
    }

    /// <summary>
    /// 查看状态菜单回调：以气泡提示当前状态、模式、剩余时间与输入空闲时间。
    /// </summary>
    /// <param name="sender">事件发送者，未使用。</param>
    /// <param name="e">事件参数，未使用。</param>
    private void OnShowStatusClick(object? sender, EventArgs e)
    {
        _notifyIcon.ShowBalloonTip(4000, "防锁屏小工具", BuildStatusText(), ToolTipIcon.Info);
    }

    /// <summary>
    /// 双击托盘图标回调：显示当前状态气泡提示。
    /// </summary>
    /// <param name="sender">事件发送者，未使用。</param>
    /// <param name="e">事件参数，未使用。</param>
    private void OnNotifyIconDoubleClick(object? sender, EventArgs e)
    {
        _notifyIcon.ShowBalloonTip(4000, "防锁屏小工具", BuildStatusText(), ToolTipIcon.Info);
    }

    /// <summary>
    /// 退出菜单回调：触发统一的安全退出流程。
    /// </summary>
    /// <param name="sender">事件发送者，未使用。</param>
    /// <param name="e">事件参数，未使用。</param>
    private void OnExitClick(object? sender, EventArgs e)
    {
        Trace.TraceInformation("用户通过托盘菜单退出。");
        ExitGracefully();
    }

    /// <summary>
    /// 应用程序退出事件回调：统一释放托盘资源与保活状态。
    /// </summary>
    /// <param name="sender">事件发送者，未使用。</param>
    /// <param name="e">事件参数，未使用。</param>
    private void OnApplicationExit(object? sender, EventArgs e)
    {
        ReleaseResources();
    }

    /// <summary>
    /// 执行安全退出：停止定时器并结束消息循环，保活状态由退出事件统一释放。
    /// </summary>
    private void ExitGracefully()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _stateTimer.Stop();
        Application.Exit();
    }

    /// <summary>
    /// 释放托盘图标、菜单、定时器与保活状态，保证所有退出路径都不残留系统状态。
    /// </summary>
    private void ReleaseResources()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        _stateTimer.Stop();
        _stateTimer.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        _keepAwakeService.Dispose();
    }

    /// <summary>
    /// 刷新托盘图标提示文字与菜单可见性。
    /// </summary>
    private void UpdateUI()
    {
        _modeMenuItem.Text = _keepAwakeService.IsHeartbeatEnabled
            ? "切换到纯被动保活"
            : "切换到零位移心跳保活";
        _startNowMenuItem.Visible = _state != RunState.Active;

        int idle = _keepAwakeService.GetIdleSeconds();
        string mode = _keepAwakeService.IsHeartbeatEnabled ? "心跳" : "纯被动";
        string status = _state switch
        {
            RunState.WaitingForInactivity =>
                $"等待空闲 {FormatIdle(idle)}/{InactivityTriggerSeconds / 60}分",
            RunState.Active =>
                $"{mode} · 剩余 {FormatRemaining()} · 空闲 {FormatIdle(idle)}",
            _ => "已停止保活"
        };
        _notifyIcon.Text = $"防锁屏 · {status}";
    }

    /// <summary>
    /// 构建状态气泡提示文本。
    /// </summary>
    /// <returns>包含状态、模式、剩余时间与输入空闲时间的多行文本。</returns>
    private string BuildStatusText()
    {
        int idle = _keepAwakeService.GetIdleSeconds();
        string idleText = idle < 0 ? "未知" : $"{idle} 秒";
        string mode = _keepAwakeService.IsHeartbeatEnabled
            ? $"零位移心跳（每 {_keepAwakeService.HeartbeatInterval} 秒）"
            : "纯被动保活";
        string stateText = _state switch
        {
            RunState.WaitingForInactivity =>
                $"等待空闲（需连续空闲 {InactivityTriggerSeconds / 60} 分钟，当前 {idleText}）",
            RunState.Active => $"保活中，剩余 {FormatRemaining()}",
            _ => "保活已停止，软件继续运行"
        };
        return $"状态：{stateText}{Environment.NewLine}模式：{mode}{Environment.NewLine}输入空闲：{idleText}";
    }

    /// <summary>
    /// 格式化剩余时间为紧凑文本，供托盘提示使用。
    /// </summary>
    /// <returns>剩余时间文本。</returns>
    private string FormatRemaining()
    {
        TimeSpan span = TimeSpan.FromSeconds(_remainingSeconds);
        return span.TotalHours >= 1
            ? $"{span.Hours}小时{span.Minutes}分"
            : $"{span.Minutes}分{span.Seconds}秒";
    }

    /// <summary>
    /// 格式化空闲秒数为紧凑文本，查询失败显示为未知。
    /// </summary>
    /// <param name="idleSeconds">空闲秒数，负数表示查询失败。</param>
    /// <returns>空闲时间文本。</returns>
    private static string FormatIdle(int idleSeconds)
    {
        if (idleSeconds < 0)
        {
            return "未知";
        }

        return idleSeconds >= 60
            ? $"{idleSeconds / 60}分{idleSeconds % 60}秒"
            : $"{idleSeconds}秒";
    }

    /// <summary>
    /// 重写释放逻辑，确保消息循环异常终止时也能释放托盘资源与保活状态。
    /// </summary>
    /// <param name="disposing">true 表示显式释放托管资源。</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ReleaseResources();
        }

        base.Dispose(disposing);
    }
}

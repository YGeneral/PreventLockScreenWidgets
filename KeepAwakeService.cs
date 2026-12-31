using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace PreventLockScreenWidgets;

/// <summary>
/// 作用：实现防锁屏保活逻辑，在同一线程声明、停止与重启系统执行状态，并可按需启用零位移心跳以重置输入空闲计时器。
/// 作者：破军
/// 创建时间：2026-12-10
/// </summary>
internal sealed class KeepAwakeService : IDisposable
{
    /// <summary>零位移心跳的间隔秒数，明显小于 Windows 可配置的最短 1 分钟锁屏超时。</summary>
    private const int HeartbeatIntervalSeconds = 20;

    /// <summary>创建服务时记录的线程标识，用于保证设置与释放执行状态在同一线程完成。</summary>
    private readonly int _ownerThreadId;

    /// <summary>单个输入事件结构的字节大小，在构造时计算并缓存。</summary>
    private readonly int _inputStructSize;

    /// <summary>在 UI 线程触发的心跳定时器。</summary>
    private readonly Timer _heartbeatTimer;

    /// <summary>标识当前是否启用了零位移心跳模式。</summary>
    private bool _heartbeatEnabled;

    /// <summary>标识当前是否正在保活，只有保活中才持有系统执行状态。</summary>
    private bool _started;

    /// <summary>标识服务是否已释放，避免重复释放。</summary>
    private bool _disposed;

    /// <summary>
    /// 初始化保活服务，必须在长生命周期的 UI 线程上创建。
    /// </summary>
    public KeepAwakeService()
    {
        _ownerThreadId = Environment.CurrentManagedThreadId;
        _inputStructSize = Marshal.SizeOf<NativeMethods.Input>();
        _heartbeatTimer = new Timer
        {
            Interval = HeartbeatIntervalSeconds * 1000
        };
        _heartbeatTimer.Tick += OnHeartbeatTick;
    }

    /// <summary>获取当前是否启用了零位移心跳模式。</summary>
    public bool IsHeartbeatEnabled => _heartbeatEnabled;

    /// <summary>获取当前是否正在保活。</summary>
    public bool IsStarted => _started;

    /// <summary>获取零位移心跳的间隔秒数，供界面显示。</summary>
    public int HeartbeatInterval => HeartbeatIntervalSeconds;

    /// <summary>
    /// 启动保活：声明持续的系统与显示器执行状态，阻止系统睡眠与显示器关闭。
    /// 若已处于保活中则直接返回，避免重复声明；失败时抛出业务异常，交由上层处理。
    /// </summary>
    public void Start()
    {
        EnsureOwnerThread();
        ThrowIfDisposed();

        if (_started)
        {
            return;
        }

        if (!DeclareExecutionState())
        {
            throw new InvalidOperationException("声明系统执行状态失败，保活服务无法启动。");
        }

        _started = true;
        if (_heartbeatEnabled)
        {
            SendZeroDistanceInput();
            _heartbeatTimer.Start();
        }

        Trace.TraceInformation("保活服务已启动：心跳={0}。", _heartbeatEnabled);
    }

    /// <summary>
    /// 停止保活：清除本线程的执行状态声明并停止心跳，但保留服务实例以便再次启动。
    /// 必须在创建服务的同一线程调用。
    /// </summary>
    public void Stop()
    {
        EnsureOwnerThread();
        ThrowIfDisposed();

        if (!_started)
        {
            return;
        }

        _heartbeatTimer.Stop();
        ClearExecutionState();
        _started = false;
        Trace.TraceInformation("保活服务已停止，系统执行状态已恢复。");
    }

    /// <summary>
    /// 切换零位移心跳模式的启用状态。
    /// 基础执行状态声明始终保持，模式切换仅启停心跳定时器，避免跨线程或状态闪烁问题。
    /// 未启动保活时仅记录用户选择，待启动时生效。
    /// </summary>
    /// <param name="enabled">true 表示启用零位移心跳，false 表示回到纯被动模式。</param>
    public void SetHeartbeatEnabled(bool enabled)
    {
        EnsureOwnerThread();
        ThrowIfDisposed();

        if (_heartbeatEnabled == enabled)
        {
            return;
        }

        _heartbeatEnabled = enabled;

        if (!_started)
        {
            Trace.TraceInformation("已记录保活模式选择：心跳={0}，等待保活启动时生效。", enabled);
            return;
        }

        if (enabled)
        {
            SendZeroDistanceInput();
            _heartbeatTimer.Start();
        }
        else
        {
            _heartbeatTimer.Stop();
        }

        Trace.TraceInformation("保活模式已切换：零位移心跳={0}。", enabled);
    }

    /// <summary>
    /// 获取距最后一次用户输入的空闲秒数，用于判断是否达到空闲阈值及界面自检。
    /// 查询失败时返回 -1，避免向界面暴露内部异常。
    /// </summary>
    /// <returns>空闲秒数；查询失败返回 -1。</returns>
    public int GetIdleSeconds()
    {
        NativeMethods.LastInputInfo info = new()
        {
            Size = (uint)Marshal.SizeOf<NativeMethods.LastInputInfo>()
        };

        if (!NativeMethods.GetLastInputInfo(ref info))
        {
            Trace.TraceWarning("查询最后输入时间失败，错误码 {0}。", Marshal.GetLastWin32Error());
            return -1;
        }

        uint elapsed = unchecked((uint)Environment.TickCount - info.Time);
        return (int)(elapsed / 1000);
    }

    /// <summary>
    /// 释放保活服务：停止保活并释放心跳定时器，保证进程退出时不残留系统执行状态。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        EnsureOwnerThread();
        Stop();
        _heartbeatTimer.Dispose();
        _disposed = true;
        Trace.TraceInformation("保活服务已释放。");
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// 重新声明持续的系统与显示器执行状态。
    /// </summary>
    /// <returns>声明成功返回 true，失败返回 false。</returns>
    private static bool DeclareExecutionState()
    {
        NativeMethods.ExecutionState flags = NativeMethods.ExecutionState.Continuous
            | NativeMethods.ExecutionState.SystemRequired
            | NativeMethods.ExecutionState.DisplayRequired;

        return NativeMethods.SetThreadExecutionState(flags) != 0;
    }

    /// <summary>
    /// 清除本线程的系统执行状态声明，恢复系统原有的空闲策略。
    /// </summary>
    private static void ClearExecutionState()
    {
        uint previous = NativeMethods.SetThreadExecutionState(NativeMethods.ExecutionState.Continuous);
        if (previous == 0)
        {
            Trace.TraceWarning("释放系统执行状态失败，错误码 {0}。", Marshal.GetLastWin32Error());
        }
    }

    /// <summary>
    /// 发送一次零位移鼠标移动事件：光标不移动、不点击、不按键、不改变焦点、不遮挡页面，
    /// 仅用于重置系统的输入空闲计时器。
    /// </summary>
    private void SendZeroDistanceInput()
    {
        NativeMethods.Input[] inputs =
        [
            new NativeMethods.Input
            {
                Type = NativeMethods.InputMouse,
                Data = new NativeMethods.InputUnion
                {
                    Mouse = new NativeMethods.MouseInput
                    {
                        Dx = 0,
                        Dy = 0,
                        DwFlags = NativeMethods.MouseEventMove,
                        Time = 0,
                        DwExtraInfo = IntPtr.Zero
                    }
                }
            }
        ];

        uint sent = NativeMethods.SendInput((uint)inputs.Length, inputs, _inputStructSize);
        if (sent != inputs.Length)
        {
            Trace.TraceWarning("发送零位移输入未完全成功：期望 {0}，实际 {1}，错误码 {2}。",
                inputs.Length, sent, Marshal.GetLastWin32Error());
        }
    }

    /// <summary>
    /// 心跳定时器回调：在同一 UI 线程重新声明执行状态并发送零位移输入。
    /// </summary>
    /// <param name="sender">事件发送者，未使用。</param>
    /// <param name="e">事件参数，未使用。</param>
    private void OnHeartbeatTick(object? sender, EventArgs e)
    {
        if (!_started || !_heartbeatEnabled || _disposed)
        {
            return;
        }

        if (!DeclareExecutionState())
        {
            Trace.TraceWarning("心跳期间重新声明执行状态失败，错误码 {0}。", Marshal.GetLastWin32Error());
        }

        SendZeroDistanceInput();
    }

    /// <summary>
    /// 校验当前调用线程是否为创建服务时的线程。
    /// </summary>
    private void EnsureOwnerThread()
    {
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
        {
            throw new InvalidOperationException("保活服务必须在创建它的 UI 线程上调用。");
        }
    }

    /// <summary>
    /// 校验服务是否已释放。
    /// </summary>
    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}

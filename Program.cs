using System.Diagnostics;
using System.Windows.Forms;

namespace PreventLockScreenWidgets;

/// <summary>
/// 作用：程序入口，负责单实例检查、全局异常处理、启动配置收集与托盘消息循环启动。
/// 作者：破军
/// 创建时间：2026-12-10
/// </summary>
internal static class Program
{
    /// <summary>单实例互斥体名称，防止重复启动导致保活状态叠加。</summary>
    private const string MutexName = "PreventLockScreenWidgets_SingleInstance_6B8F3A";

    /// <summary>
    /// 应用程序入口点，配置 WinForms 环境后显示启动配置对话框并运行托盘上下文。
    /// </summary>
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using Mutex mutex = new(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("防锁屏小工具已在运行，请勿重复启动。", "提示",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += OnThreadException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        TrayApplicationContext? context = null;
        try
        {
            using StartupConfigForm configForm = new();
            if (configForm.ShowDialog() != DialogResult.OK)
            {
                return;
            }

            context = new TrayApplicationContext(configForm.DurationMinutes, configForm.HeartbeatEnabled,
                configForm.EndAction);
            Application.Run(context);
        }
        catch (Exception exception)
        {
            Trace.TraceError("启动或运行过程中发生异常：{0}", exception);
            context?.Dispose();
            MessageBox.Show("程序遇到错误，已安全退出。详细信息请查看跟踪日志。", "防锁屏小工具",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// UI 线程未处理异常回调：记录完整堆栈并尝试安全退出。
    /// </summary>
    /// <param name="sender">事件发送者，未使用。</param>
    /// <param name="e">包含未处理异常的事件参数。</param>
    private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
    {
        Trace.TraceError("UI 线程发生未处理异常：{0}", e.Exception);
        TryExit();
    }

    /// <summary>
    /// 非 UI 线程未处理异常回调：记录完整堆栈并尝试安全退出。
    /// </summary>
    /// <param name="sender">事件发送者，未使用。</param>
    /// <param name="e">包含异常对象的事件参数。</param>
    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Trace.TraceError("发生未处理异常：{0}", e.ExceptionObject as Exception ?? e.ExceptionObject);
        TryExit();
    }

    /// <summary>
    /// 尝试安全退出消息循环，退出事件会统一释放保活状态。
    /// </summary>
    private static void TryExit()
    {
        try
        {
            Application.Exit();
        }
        catch (Exception exception)
        {
            Trace.TraceError("退出过程中发生异常：{0}", exception);
        }
    }
}

using System.Drawing;
using System.Windows.Forms;

namespace PreventLockScreenWidgets;

/// <summary>
/// 作用：定义保活结束后的软件行为，供启动配置界面选择。
/// 作者：破军
/// 创建时间：2026-12-10
/// </summary>
internal enum EndAction
{
    /// <summary>保活结束后关闭软件。</summary>
    CloseApplication,

    /// <summary>保活结束后仅停止保活，软件继续在托盘运行。</summary>
    StopKeepAwakeOnly
}

/// <summary>
/// 作用：在启动时一次性收集保活总时长、保活模式与结束行为，确认后立即关闭，作为纯配置入口不参与保活过程。
/// 作者：破军
/// 创建时间：2026-12-10
/// </summary>
internal sealed class StartupConfigForm : Form
{
    /// <summary>时长输入控件，限定范围为 1 到 1440 分钟。</summary>
    private readonly NumericUpDown _durationInput;

    /// <summary>纯被动模式单选项。</summary>
    private readonly RadioButton _passiveOption;

    /// <summary>零位移心跳模式单选项。</summary>
    private readonly RadioButton _heartbeatOption;

    /// <summary>结束后关闭软件单选项。</summary>
    private readonly RadioButton _closeOption;

    /// <summary>结束后仅停止保活单选项。</summary>
    private readonly RadioButton _stopOption;

    /// <summary>
    /// 初始化启动配置对话框，构建时长输入、模式选择、结束行为选择与操作按钮。
    /// </summary>
    public StartupConfigForm()
    {
        Text = "防锁屏小工具 - 启动配置";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(460, 378);

        _durationInput = InitializeDurationControls();
        InitializeModeControls(out _passiveOption, out _heartbeatOption);
        InitializeEndActionControls(out _closeOption, out _stopOption);
        InitializeButtons();
    }

    /// <summary>获取用户设置的保活总时长，单位为分钟。</summary>
    public int DurationMinutes => (int)_durationInput.Value;

    /// <summary>获取用户是否选择了零位移心跳模式。</summary>
    public bool HeartbeatEnabled => _heartbeatOption.Checked;

    /// <summary>获取用户选择的保活结束行为。</summary>
    public EndAction EndAction => _closeOption.Checked ? EndAction.CloseApplication : EndAction.StopKeepAwakeOnly;

    /// <summary>
    /// 创建时长输入控件与说明文字，默认值为 30 分钟。
    /// </summary>
    /// <returns>时长输入控件实例。</returns>
    private NumericUpDown InitializeDurationControls()
    {
        Label durationLabel = new()
        {
            Text = "保活总时长（分钟）：",
            Location = new Point(20, 24),
            AutoSize = true
        };

        NumericUpDown durationInput = new()
        {
            Minimum = 1,
            Maximum = 1440,
            Value = 30,
            Location = new Point(180, 20),
            Width = 120
        };

        Label durationHint = new()
        {
            Text = "可设置 1 至 1440 分钟；从保活实际启动时开始计时。",
            Location = new Point(20, 52),
            AutoSize = true,
            ForeColor = SystemColors.GrayText
        };

        Controls.Add(durationLabel);
        Controls.Add(durationInput);
        Controls.Add(durationHint);
        return durationInput;
    }

    /// <summary>
    /// 创建保活模式选择控件与差异说明，默认选中零位移心跳模式。
    /// </summary>
    /// <param name="passive">输出纯被动模式单选项。</param>
    /// <param name="heartbeat">输出零位移心跳模式单选项。</param>
    private void InitializeModeControls(out RadioButton passive, out RadioButton heartbeat)
    {
        GroupBox modeGroup = new()
        {
            Text = "保活模式",
            Location = new Point(20, 82),
            Size = new Size(420, 128)
        };

        passive = new RadioButton
        {
            Text = "纯被动保活（不注入任何输入）",
            Location = new Point(15, 26),
            Size = new Size(390, 24)
        };

        heartbeat = new RadioButton
        {
            Text = "零位移心跳保活（光标不动、无点击按键）",
            Location = new Point(15, 54),
            Size = new Size(390, 24),
            Checked = true
        };

        Label modeHint = new()
        {
            Text = "纯被动仅阻止关屏与睡眠，可能无法阻止屏保或策略锁屏；" +
                   "心跳模式周期性重置空闲计时器，但属于合成输入，请确认使用场景合规。",
            Location = new Point(15, 84),
            Size = new Size(390, 36),
            ForeColor = SystemColors.GrayText
        };

        modeGroup.Controls.Add(passive);
        modeGroup.Controls.Add(heartbeat);
        modeGroup.Controls.Add(modeHint);
        Controls.Add(modeGroup);
    }

    /// <summary>
    /// 创建保活结束行为选择控件，默认选中关闭软件。
    /// </summary>
    /// <param name="closeOption">输出关闭软件单选项。</param>
    /// <param name="stopOption">输出仅停止保活单选项。</param>
    private void InitializeEndActionControls(out RadioButton closeOption, out RadioButton stopOption)
    {
        GroupBox endGroup = new()
        {
            Text = "保活结束后",
            Location = new Point(20, 218),
            Size = new Size(420, 108)
        };

        closeOption = new RadioButton
        {
            Text = "关闭当前软件",
            Location = new Point(15, 26),
            Size = new Size(390, 24),
            Checked = true
        };

        stopOption = new RadioButton
        {
            Text = "仅停止保活，软件继续在托盘运行",
            Location = new Point(15, 52),
            Size = new Size(390, 24)
        };

        Label endHint = new()
        {
            Text = "软件启动后先等待电脑空闲 5 分钟，达到阈值才自动开始保活；" +
                   "未达到则不会进入保活。",
            Location = new Point(15, 78),
            Size = new Size(390, 26),
            ForeColor = SystemColors.GrayText
        };

        endGroup.Controls.Add(closeOption);
        endGroup.Controls.Add(stopOption);
        endGroup.Controls.Add(endHint);
        Controls.Add(endGroup);
    }

    /// <summary>
    /// 创建确定与取消按钮，并设置为对话框的默认按钮。
    /// </summary>
    private void InitializeButtons()
    {
        Button okButton = new()
        {
            Text = "确定",
            DialogResult = DialogResult.OK,
            Location = new Point(270, 338),
            Size = new Size(80, 28)
        };

        Button cancelButton = new()
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            Location = new Point(360, 338),
            Size = new Size(80, 28)
        };

        AcceptButton = okButton;
        CancelButton = cancelButton;
        Controls.Add(okButton);
        Controls.Add(cancelButton);
    }
}

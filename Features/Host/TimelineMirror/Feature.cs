using BepInEx.Configuration;
using ClueDetail.Core;

namespace ClueDetail.Features.Host.TimelineMirror
{
    /// <summary>
    /// 剪影（0.2.0 时间线系统）里的镜子：身份/时间破坏期间按污染窗口改写帧内显示。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 只改 <c>TimelineRecorder.Capture</c> 产出的 <c>TimelineFrame</c> 副本，不碰
    /// <c>DeviceInfo.StateList</c> 真值、不广播、不影响实时镜子。
    /// </para>
    /// <para>
    /// 这个段只负责“剪影镜子改写”的总开关；具体的帧改写仍在
    /// <c>ShadowSabotage.TimelineMirrorHook</c> 里，由本段判断是否放行。
    /// </para>
    /// </remarks>
    [PatchFeature(
        "ClueTimelineMirror",
        "剪影里的镜子：身份/时间破坏期间按污染窗口改写剪影帧中镜子的显示；只改帧副本，不碰真值。",
        defaultEnabled: true,
        side: FeatureSide.Host)]
    internal partial class TimelineMirrorFeature
    {
        /// <summary>独立的子开关：关闭时剪影镜子完全走原版。</summary>
        public static ConfigEntry<bool> RewriteMirror { get; private set; }

        static void Bind(ConfigFile config, string section)
        {
            RewriteMirror = config.Bind(
                section,
                "RewriteMirror",
                true,
                "身份/时间破坏期间改写剪影帧里的镜子显示。false = 剪影镜子完全走原版。");
        }
    }
}

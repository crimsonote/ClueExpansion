using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace ClueDetail.Features.Host.DTTrap
{
    /// <summary>
    /// <c>Server.Game.MissionManager</c> 的反射访问器（发行程序集里是 internal，编译期不可见）。
    /// </summary>
    /// <remarks>
    /// 反射目标（0.1.21）：
    /// <list type="bullet">
    /// <item><c>Instance</c>（public static）</item>
    /// <item><c>WaitMissionQueue</c>（public Queue&lt;MissionData&gt;）:169168 附近</item>
    /// <item><c>ProgressMissionList</c>（public List&lt;MissionData&gt;）:169164</item>
    /// <item><c>StartNextFromQueue()</c>（private）:169535</item>
    /// <item><c>StartMission(MissionData)</c>（private）:169839</item>
    /// <item><c>AbortWarpMissions()</c>（public）:169696</item>
    /// <item><c>CheckAllCandle()</c>（public）:170237</item>
    /// </list>
    /// 反射断了只记警告，本功能的任务链部分空转，不影响游戏。
    /// </remarks>
    internal static class MissionBridge
    {
        private const string TypeName = "Server.Game.MissionManager";

        private static bool _init;
        private static Type _type;
        private static PropertyInfo _instance;
        private static PropertyInfo _waitQueue;
        private static PropertyInfo _progressList;
        private static MethodInfo _startNext;
        private static MethodInfo _abortWarp;
        private static MethodInfo _checkAllCandle;
        private static MethodInfo _armSummonCandles;

        internal static bool Ready
        {
            get
            {
                EnsureInit();
                return _type != null && _instance != null && _waitQueue != null && _progressList != null;
            }
        }

        internal static object Instance
        {
            get
            {
                EnsureInit();
                if (_instance == null)
                {
                    return null;
                }

                try
                {
                    return _instance.GetValue(null);
                }
                catch (Exception ex)
                {
                    global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：读取 MissionManager.Instance 失败。");
                    return null;
                }
            }
        }

        internal static Queue<global::Data.MissionData> WaitQueue(object manager)
        {
            EnsureInit();
            if (manager == null || _waitQueue == null)
            {
                return null;
            }

            try
            {
                return _waitQueue.GetValue(manager, null) as Queue<global::Data.MissionData>;
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：读取 WaitMissionQueue 失败。");
                return null;
            }
        }

        internal static List<global::Data.MissionData> ProgressList(object manager)
        {
            EnsureInit();
            if (manager == null || _progressList == null)
            {
                return null;
            }

            try
            {
                return _progressList.GetValue(manager, null) as List<global::Data.MissionData>;
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：读取 ProgressMissionList 失败。");
                return null;
            }
        }

        internal static bool HasInProgress(int missionType)
        {
            object manager = Instance;
            List<global::Data.MissionData> list = ProgressList(manager);
            if (list == null)
            {
                return false;
            }

            for (int i = 0; i < list.Count; i++)
            {
                var data = list[i];
                if (data != null && data.Type == missionType)
                {
                    return true;
                }
            }

            return false;
        }

        internal static void StartNextFromQueue()
        {
            EnsureInit();
            object manager = Instance;
            if (manager == null || _startNext == null)
            {
                return;
            }

            try
            {
                _startNext.Invoke(manager, null);
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：调用 StartNextFromQueue 失败。");
            }
        }

        internal static void AbortWarpMissions()
        {
            EnsureInit();
            object manager = Instance;
            if (manager == null || _abortWarp == null)
            {
                return;
            }

            try
            {
                _abortWarp.Invoke(manager, null);
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：调用 AbortWarpMissions 失败。");
            }
        }

        internal static bool CheckAllCandle()
        {
            EnsureInit();
            object manager = Instance;
            if (manager == null || _checkAllCandle == null)
            {
                return false;
            }

            try
            {
                object value = _checkAllCandle.Invoke(manager, null);
                return value is bool b && b;
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：调用 CheckAllCandle 失败。");
                return false;
            }
        }

        internal static void ArmSummonCandles()
        {
            EnsureInit();
            object manager = Instance;
            if (manager == null || _armSummonCandles == null)
            {
                return;
            }

            try
            {
                _armSummonCandles.Invoke(manager, null);
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：调用 ArmSummonCandles 失败。");
            }
        }

        internal static global::Data.MissionData MissionDataOf(int missionType)
        {
            try
            {
                return Managers.Data.GetMissionData(missionType);
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, $"DT陷阱：读取 MissionData({missionType}) 失败。");
                return null;
            }
        }

        private static void EnsureInit()
        {
            if (_init)
            {
                return;
            }

            _init = true;
            try
            {
                _type = AccessTools.TypeByName(TypeName);
                if (_type == null)
                {
                    global::ClueDetail.Core.Log.Warn(
                        $"DT陷阱：找不到类型 {TypeName}，任务链部分将空转。");
                    return;
                }

                _instance = _type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                _waitQueue = _type.GetProperty("WaitMissionQueue", BindingFlags.Public | BindingFlags.Instance);
                _progressList = _type.GetProperty("ProgressMissionList", BindingFlags.Public | BindingFlags.Instance);
                _startNext = AccessTools.Method(_type, "StartNextFromQueue", Type.EmptyTypes);
                _abortWarp = AccessTools.Method(_type, "AbortWarpMissions", Type.EmptyTypes);
                _checkAllCandle = AccessTools.Method(_type, "CheckAllCandle", Type.EmptyTypes);
                _armSummonCandles = AccessTools.Method(_type, "ArmSummonCandles", Type.EmptyTypes);

                if (_instance == null || _waitQueue == null || _progressList == null)
                {
                    global::ClueDetail.Core.Log.Warn(
                        "DT陷阱：MissionManager 的成员形状与 0.1.21 不符，任务链部分将空转。");
                }
            }
            catch (Exception ex)
            {
                global::ClueDetail.Core.Log.Exception(ex, "DT陷阱：MissionManager 反射初始化失败。");
            }
        }
    }
}

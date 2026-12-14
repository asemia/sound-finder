using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SoundFinder
{
    /// <summary>一個正在使用喇叭的程序（來自 Windows 音量混合器）。</summary>
    class AudioSession
    {
        public int Pid;
        public float Peak;        // 目前音量峰值 0～1
        public bool SystemSounds; // Windows 系統音效
    }

    /// <summary>讀 Windows 音量混合器（WASAPI 音訊工作階段）：哪些程序正在送聲音到喇叭、音量多大。</summary>
    static class Audio
    {
        public static List<AudioSession> Read()
        {
            var list = new List<AudioSession>();
            IMMDeviceEnumerator en = null;
            IMMDeviceCollection col = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                // 0 = 播放裝置，1 = 使用中的裝置（喇叭、耳機、HDMI…全部都看）
                if (en.EnumAudioEndpoints(0, 1, out col) != 0 || col == null) return list;
                int n;
                col.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        if (col.Item(i, out dev) != 0 || dev == null) continue;
                        ReadDevice(dev, list);
                    }
                    catch { }
                    finally { Release(dev); }
                }
            }
            catch { }
            finally { Release(col); Release(en); }
            return list;
        }

        static void ReadDevice(IMMDevice dev, List<AudioSession> list)
        {
            Guid iid = typeof(IAudioSessionManager2).GUID;
            object o;
            if (dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o) != 0 || o == null) return;
            var mgr = (IAudioSessionManager2)o;
            IAudioSessionEnumerator se = null;
            try
            {
                if (mgr.GetSessionEnumerator(out se) != 0 || se == null) return;
                int n;
                se.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IAudioSessionControl2 c = null;
                    try
                    {
                        if (se.GetSession(i, out c) != 0 || c == null) continue;
                        int state;
                        c.GetState(out state);
                        if (state != 1) continue; // 1 = 使用中
                        uint pid;
                        c.GetProcessId(out pid);
                        float peak = 0;
                        var meter = c as IAudioMeterInformation;
                        if (meter != null) meter.GetPeakValue(out peak);
                        var s = new AudioSession();
                        s.Pid = (int)pid;
                        s.Peak = peak;
                        s.SystemSounds = c.IsSystemSoundsSession() == 0;
                        list.Add(s);
                    }
                    catch { }
                    finally { Release(c); }
                }
            }
            finally { Release(se); Release(mgr); }
        }

        static void Release(object o)
        {
            if (o != null) { try { Marshal.ReleaseComObject(o); } catch { } }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr a, int b, out IntPtr c);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr a, int b, out IntPtr c);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName(out IntPtr name);
            [PreserveSig] int SetDisplayName(IntPtr name, IntPtr ctx);
            [PreserveSig] int GetIconPath(out IntPtr path);
            [PreserveSig] int SetIconPath(IntPtr path, IntPtr ctx);
            [PreserveSig] int GetGroupingParam(out Guid g);
            [PreserveSig] int SetGroupingParam(ref Guid g, IntPtr ctx);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
            [PreserveSig] int GetSessionIdentifier(out IntPtr id);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
            [PreserveSig] int GetProcessId(out uint pid);
            [PreserveSig] int IsSystemSoundsSession();
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
        }
    }
}

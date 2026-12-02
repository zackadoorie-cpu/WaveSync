using System;
using System.Runtime.InteropServices;

namespace WaveSync.Wpf;

// Optional compatibility path using the undocumented Windows IPolicyConfig
// interface. Never used on startup or without an explicit user action.
// Interface identifiers and method order are established Windows COM ABI.
internal static class WindowsPlaybackPolicy
{
    private static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid PolicyClass = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");

    internal static void Switch(string expected,string target)
    {
        object? enumerator=null,policy=null;
        try
        {
            enumerator=Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass,true)!)!;
            var e=(IEnum)enumerator;
            ValidateRender(e,expected); ValidateRender(e,target);
            policy=Activator.CreateInstance(Type.GetTypeFromCLSID(PolicyClass,true)!)!;
            var p=(IPolicyConfig)policy;
            DefaultRoutingTransaction.Switch(expected,target,()=>ReadDefaults(e),(id,role)=>{
                ValidateRender(e,id);
                Marshal.ThrowExceptionForHR(p.SetDefaultEndpoint(id,role));
            });
        }
        finally
        {
            if(policy!=null)Marshal.ReleaseComObject(policy);
            if(enumerator!=null)Marshal.ReleaseComObject(enumerator);
        }
    }
    private static string[] ReadDefaults(IEnum e)
    {
        var result=new string[3];
        for(int role=0;role<3;role++)
        {
            Marshal.ThrowExceptionForHR(e.GetDefaultAudioEndpoint(0,role,out var dev));
            try
            {
                Marshal.ThrowExceptionForHR(dev.GetId(out var id));
                try{result[role]=Marshal.PtrToStringUni(id)??"";}
                finally{Marshal.FreeCoTaskMem(id);}
            }
            finally{Marshal.ReleaseComObject(dev);}
        }
        return result;
    }
    private static void ValidateRender(IEnum e,string id)
    {
        Marshal.ThrowExceptionForHR(e.GetDevice(id,out var dev));
        try
        {
            Marshal.ThrowExceptionForHR(dev.GetState(out uint state));
            if(state!=1)throw new InvalidOperationException("Playback endpoint is not active.");
            Marshal.ThrowExceptionForHR(((IEndpoint)dev).GetDataFlow(out int flow));
            if(flow!=0)throw new InvalidOperationException("Target is not a playback endpoint.");
        }
        finally{Marshal.ReleaseComObject(dev);}
    }

    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnum
    {
        [PreserveSig] int EnumAudioEndpoints(int flow,uint mask,out IntPtr collection);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IDevice device);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid,uint context,IntPtr parameters,out IntPtr activated);
        [PreserveSig] int OpenPropertyStore(uint access,out IntPtr store);
        [PreserveSig] int GetId(out IntPtr id);
        [PreserveSig] int GetState(out uint state);
    }
    [ComImport,Guid("1BE09788-6894-4089-8586-9A2A6C265AC5"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpoint
    {
        [PreserveSig] int GetDataFlow(out int flow);
    }
    [ComImport,Guid("F8679F50-850A-41CF-9C72-430F290290C8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        // Reserved vtable slots. Never invoked.
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)]string id,int role);
    }
}

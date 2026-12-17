using System;
using System.Collections.Concurrent;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DroidDesk {
// ADB's long-lived mDNS listener can become stale after changing networks.
// Ask Windows DNS-SD for a single current QR instance or the just-paired GUID.
// All authentication and connections still go through the selected ADB.
internal static class AdbDiscovery {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Request {
        public uint Version,InterfaceIndex;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        public Completion Callback;
        public IntPtr Context;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Instance {
        public IntPtr Name,Host,IPv4,IPv6;
        public ushort Port;
    }
    delegate void Completion(uint status,IntPtr context,IntPtr instance);
    [DllImport("dnsapi.dll")] static extern uint DnsServiceResolve(ref Request request,ref IntPtr cancel);
    [DllImport("dnsapi.dll")] static extern uint DnsServiceResolveCancel(ref IntPtr cancel);
    [DllImport("dnsapi.dll")] static extern void DnsServiceFreeInstance(IntPtr instance);
    static readonly Completion completed=Complete;
    static readonly ConcurrentDictionary<IntPtr,TaskCompletionSource<Discovery>> pending=new ConcurrentDictionary<IntPtr,TaskCompletionSource<Discovery>>();
    static int sequence;
    static void Complete(uint status,IntPtr context,IntPtr instance){
        try {
            if(!pending.TryGetValue(context,out var result))return;
            Discovery answer=null;
            if(status==0&&instance!=IntPtr.Zero){
                var item=Marshal.PtrToStructure<Instance>(instance);
                if(item.Name!=IntPtr.Zero&&item.IPv4!=IntPtr.Zero&&item.Port>0){
                    var ip=new IPAddress((uint)Marshal.ReadInt32(item.IPv4));
                    if(!IPAddress.IsLoopback(ip)&&!ip.Equals(IPAddress.Any)&&ip.GetAddressBytes()[0]<224)
                        answer=new Discovery{Name=Marshal.PtrToStringUni(item.Name).TrimEnd('.'),Address=ip+":"+item.Port};
                }
            }
            result.TrySetResult(answer);
        }finally{if(instance!=IntPtr.Zero)DnsServiceFreeInstance(instance);}
    }
    // Called on a worker. A late completion cannot be used for a later QR.
    internal static Discovery Resolve(string name,bool pair){
        if(!Regex.IsMatch(name??"",pair?@"\Astudio-[0-9a-f]{16}\z":@"\Aadb-[A-Za-z0-9_.-]{1,128}(?: \([0-9]{1,5}\))?\z"))return null;
        var full=name+(pair?"._adb-tls-pairing":"._adb-tls-connect")+"._tcp.local";
        var request=new Request{Version=1,Name=full,Callback=completed,Context=new IntPtr(Interlocked.Increment(ref sequence))};
        var result=new TaskCompletionSource<Discovery>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(!pending.TryAdd(request.Context,result))return null;
        try{
            var cancel=IntPtr.Zero;
            const uint Pending=9506;
            if(DnsServiceResolve(ref request,ref cancel)!=Pending)return null;
            if(!result.Task.Wait(2000)){DnsServiceResolveCancel(ref cancel);return null;}
            var found=result.Task.Result;
            if(found==null||!String.Equals(found.Name,full,StringComparison.OrdinalIgnoreCase))return null;
            return new Discovery{Name=name,Pair=pair,Address=found.Address};
        }catch(EntryPointNotFoundException){return null;}
        catch(DllNotFoundException){return null;}
        finally{pending.TryRemove(request.Context,out _);}
    }
}
}

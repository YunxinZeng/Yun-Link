// SPDX-License-Identifier: GPL-3.0-only
// Local regression target only. This mode exits before any UI, listener or legacy transport starts.
using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace DroidDesk {
internal static class HostCore {
    const string Library="AndroidDesk.Host.dll";
    [StructLayout(LayoutKind.Sequential)]
    internal struct Request {
        public int Width, Height, Fps, ConfiguredKbps, MaximumKbps, Numerator, Denominator, Format, DynamicRange, BudgetKbps, InitialFec;
    }

    [DllImport(Library, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern int DeskReadAnnounceV1([In] byte[] data,int length,uint hostFec,int ceiling,out Request request,int size);
    [DllImport(Library, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern int DeskPlanFecV1(uint data,uint percent,uint minimum,out uint parity);
    [DllImport(Library, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern int DeskTestHostV1();

    [DllImport(Library, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern int DeskTestDuplicationV1(out uint width,out uint height,out uint format);

    [DllImport(Library, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern int DeskTestNvencV1([In] byte[] packet,int length,out int sdk,out uint encodedBytes,out int budget,[Out] byte[] output,int capacity);

    internal static bool ReadAnnounce(byte[] packet,out Request request, int ceiling=0) {
        return DeskReadAnnounceV1(packet,packet.Length,20,ceiling,out request,Marshal.SizeOf(typeof(Request)))==0;
    }

    static void AuditProcess(StreamWriter file, Process proc) {
        using(var query=new ManagementObjectSearcher("SELECT ParentProcessId FROM Win32_Process WHERE ProcessId="+proc.Id))
        using(var rows=query.Get()){
            foreach(ManagementObject row in rows)file.WriteLine("parentPid={0}",row["ParentProcessId"]);
        }
        using(var query=new ManagementObjectSearcher("SELECT Name FROM Win32_Process WHERE ParentProcessId="+proc.Id))
        using(var rows=query.Get())file.WriteLine("children at sample={0}",rows.Count);
        foreach(var table in new []{"MSFT_NetTCPConnection","MSFT_NetUDPEndpoint"}){
            using(var query=new ManagementObjectSearcher(@"root\StandardCimv2","SELECT LocalPort FROM "+table+" WHERE OwningProcess="+proc.Id))
            using(var rows=query.Get()){
                file.WriteLine("{0} owned at sample={1}",table,rows.Count);
                foreach(ManagementObject row in rows)file.WriteLine("port={0}",row["LocalPort"]);
            }
        }
        proc.Refresh();
        var modules=proc.Modules.Cast<ProcessModule>().Select(m=>m.ModuleName).OrderBy(n=>n).ToArray();
        file.WriteLine("Loaded modules at sample: "+string.Join(",",modules));
        if(modules.Any(m=>m.Equals("DeskMedia.dll",StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("Legacy media loaded");
    }

    internal static int Verify() {
        var root=AppDomain.CurrentDomain.BaseDirectory;
        var log=Path.Combine(root,"host-check.log");
        using(var file=new StreamWriter(log,false,new UTF8Encoding(false)){AutoFlush=true}){
            try {
                var proc=Process.GetCurrentProcess();
                file.WriteLine("Offline integration pid={0} exe={1}",proc.Id,Path.GetFileName(proc.MainModule.FileName));
                int rc=DeskTestHostV1();
                var lib=proc.Modules.Cast<ProcessModule>().Single(m=>string.Equals(m.ModuleName,Library,StringComparison.OrdinalIgnoreCase));
                if(!string.Equals(lib.FileName,Path.Combine(root,Library),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Unexpected module path");
                file.WriteLine("Loaded application-local {0} bytesInMemory={1}",lib.ModuleName,lib.ModuleMemorySize);
                if(rc!=0)throw new InvalidOperationException("Host lifecycle check "+rc);
                file.WriteLine("PASS launch tickets, wrong peer, repeat claim and balanced releases, activation, expiry");
                file.WriteLine("PASS clipboard bridge, synthetic bytes only, no system clipboard");
                uint parity;
                int blocks=DeskPlanFecV1(100,20,2,out parity);
                if(blocks<=0 || parity!=20)throw new InvalidOperationException("FEC plan "+blocks+" / "+parity);
                file.WriteLine("PASS FEC data=100 percent=20 blocks={0} parity={1}",blocks,parity);
                var data=File.ReadAllBytes(Path.Combine(root,"vplus-h264.rtsp"));
                Request r;
                if(!ReadAnnounce(data,out r))throw new InvalidDataException("V+ ANNOUNCE rejected");
                file.WriteLine("ANNOUNCE bytes={0} width={1} height={2} fps={3} configuredKbps={4} maximumKbps={5} rate={6}/{7} format={8} dynamicRange={9}",
                    data.Length,r.Width,r.Height,r.Fps,r.ConfiguredKbps,r.MaximumKbps,r.Numerator,r.Denominator,r.Format,r.DynamicRange);
                if(r.Width!=3440 || r.Height!=1440 || r.Fps!=165 || r.ConfiguredKbps!=85000 || r.MaximumKbps!=68000)
                    throw new InvalidDataException("Request mismatch");
                file.WriteLine("Foundation theoretical budget only, hostFec={0}% ceiling=none budgetKbps={1}",r.InitialFec,r.BudgetKbps);
                if(r.InitialFec!=20 || r.BudgetKbps<=0 || !ReadAnnounce(data,out r,50000) || r.BudgetKbps>50000 || r.ConfiguredKbps!=85000)
                    throw new InvalidDataException("Budget or ceiling not applied");
                file.WriteLine("Foundation theoretical budget only, hostFec={0}% ceiling=50000 budgetKbps={1}",r.InitialFec,r.BudgetKbps);
                var bad=Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(data).Replace("maxFPS:165","maxFPS:NaN"));
                if(ReadAnnounce(bad,out r)|| ReadAnnounce(new byte[16385],out r)||ReadAnnounce(new byte[8],out r))
                    throw new InvalidDataException("Invalid input accepted");
                file.WriteLine("PASS request fields, invalid number, oversize and malformed messages");
                uint width,height,format;
                rc=DeskTestDuplicationV1(out width,out height,out format);
                if(rc!=0 || width==0 || height==0)throw new InvalidOperationException("DXGI acquisition "+rc);
                file.WriteLine("PASS Foundation DXGI acquired and released texture {0}x{1} format={2}, no readback",width,height,format);
                var output=new byte[4*1024*1024];
                var codecs=new []{"h264","hevc","av1"};
                for(int i=0;i<codecs.Length;i++){
                    string codec=codecs[i];
                    var offer=File.ReadAllBytes(Path.Combine(root,"vplus-"+codec+".rtsp"));
                    if(!ReadAnnounce(offer,out r) || r.Format!=i || r.BudgetKbps!=70256)
                        throw new InvalidDataException("Unexpected "+codec+" ANNOUNCE");
                    int sdk,kbps;
                    uint encodedBytes;
                    rc=DeskTestNvencV1(offer,offer.Length,out sdk,out encodedBytes,out kbps,output,output.Length);
                    if(rc!=0 || encodedBytes==0 || kbps!=r.BudgetKbps)throw new InvalidOperationException(codec+" NVENC check "+rc);
                    using(var dump=File.Create(Path.Combine(root,"synthetic."+codec)))dump.Write(output,0,(int)encodedBytes);
                    file.WriteLine("PASS Foundation NVENC sdk={0} synthetic {1} keyframe {2}x{3}, configured fps={4} budgetKbps={5}, encodedBytes={6}",sdk,codec,r.Width,r.Height,r.Fps,kbps,encodedBytes);
                }
                AuditProcess(file,proc);
                file.WriteLine("No sustained rate measurement, transport, decoder, rendering or persistent authorization in this run");
                return 0;
            }catch(Exception ex){
                file.WriteLine("FAIL {0} {1}",ex.GetType().Name,ex.Message);
                return 1;
            }
        }
    }
}
}

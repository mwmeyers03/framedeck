using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

// Device-wide NVIDIA utilization plus CPU time of the busiest thread of
// this game. Neither a low GPU reading nor total CPU use identifies a CPU limit.
sealed class LoadMeter {
    [StructLayout(LayoutKind.Sequential)] struct Usage {public uint gpu,memory;}
    [StructLayout(LayoutKind.Sequential)] struct Vram {public ulong total,free,used;}
    const string Lib="nvml.dll";
    [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlInit_v2();
    [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetCount_v2(out uint n);
    [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetHandleByIndex_v2(uint n,out IntPtr h);
    [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetUtilizationRates(IntPtr h,out Usage rates);
    [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetMemoryInfo(IntPtr h,out Vram memory);
    static IntPtr device;
    static bool tried;
    static bool Nvidia(){
        if(!tried){
            tried=true;uint n;IntPtr h;
            if(nvmlInit_v2()==0&&nvmlDeviceGetCount_v2(out n)==0&&n==1&&nvmlDeviceGetHandleByIndex_v2(0,out h)==0)device=h;
        }
        return device!=IntPtr.Zero;
    }
    Dictionary<int,long> previous=new Dictionary<int,long>();
    long stamp;
    int pid;
    readonly List<double> gpu=new List<double>(),hot=new List<double>(),memory=new List<double>();
    public void Reset(){gpu.Clear();hot.Clear();memory.Clear();previous.Clear();stamp=0;}
    public void Poll(int id){
        long now=Stopwatch.GetTimestamp();
        if(id!=pid||now-stamp>6L*Stopwatch.Frequency)Reset();
        pid=id;
        try{
            Usage u;Vram v;
            if(Nvidia()&&nvmlDeviceGetUtilizationRates(device,out u)==0&&u.gpu<=100){
                gpu.Add(u.gpu);
                if(nvmlDeviceGetMemoryInfo(device,out v)==0&&v.total>0)memory.Add(100.0*v.used/v.total);
            }
        }catch{device=IntPtr.Zero;}
        try{
            using(var p=Process.GetProcessById(id)){
                var next=new Dictionary<int,long>();double max=-1;
                foreach(ProcessThread t in p.Threads)using(t){
                    try{
                        long before,ticks=t.TotalProcessorTime.Ticks;next[t.Id]=ticks;
                        if(stamp>0&&now>stamp&&previous.TryGetValue(t.Id,out before)&&ticks>=before)
                            max=Math.Max(max,(ticks-before)*100.0*Stopwatch.Frequency/TimeSpan.TicksPerSecond/(now-stamp));
                    }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
                }
                if(max>=0)hot.Add(Math.Min(100,max));
                previous=next;stamp=now;
            }
        }catch{previous.Clear();stamp=0;}
        foreach(var values in new[]{gpu,hot,memory})if(values.Count>16)values.RemoveAt(0);
    }
    static double Median(List<double> v){
        return v.Count<6?-1:v.OrderBy(x=>x).ElementAt(v.Count/2);
    }
    internal double GPU {get{return Median(gpu);}}
    internal double Thread {get{return Median(hot);}}
    internal double Memory {get{return Median(memory);}}
    internal static string Limit(double g,double t){
        if(g<0)return "Unknown";
        if(g>=95)return t>=88?"Mixed":"GPU likely";
        if(g<=85)return t>=88?"CPU likely":"Cap / wait?";
        return "Mixed";
    }
    internal static string Value(double v){return v<0?"—":v.ToString("F0")+"%";}
    public string Reading {get{return GPU<0&&Thread<0?"Waiting for load samples":
        Limit(GPU,Thread)+"    /    GPU "+Value(GPU)+"    /    Busiest game thread "+Value(Thread)+"    /    VRAM "+Value(Memory);}}
}

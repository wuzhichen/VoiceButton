# Run the two offline binaries on private, non-input desktops. Never switch
# desktops, stop a process or send input to the interactive session.
$ErrorActionPreference = 'Stop'
if (-not ('VoiceButton.LocalControlRun' -as [type])) {
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;
namespace VoiceButton {
public static class LocalControlRun {
  [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
  struct StartupInfo {
    public int cb;
    public string lpReserved, lpDesktop, lpTitle;
    public uint x,y,w,h,cx,cy,fill,flags;
    public ushort show,reserved2;
    public IntPtr reserved3,stdin,stdout,stderr;
  }
  [StructLayout(LayoutKind.Sequential)]struct ProcessInfo { public IntPtr process, thread;public uint pid,tid; }
  [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
  static extern IntPtr CreateDesktop(string desktop,IntPtr device,IntPtr devmode,uint flags,uint access,IntPtr sa);
  [DllImport("user32.dll")]static extern bool CloseDesktop(IntPtr desk);
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
  static extern bool CreateProcess(string app,StringBuilder cmd,IntPtr pa,IntPtr ta,bool inherit,uint flags,IntPtr env,string dir,ref StartupInfo si,out ProcessInfo pi);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint timeout);
  [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h,out uint code);
  public static uint Run(string path){
    string name="VoiceButtonLab_"+Guid.NewGuid().ToString("N");
    // Read/write objects, create windows and menus, register a hook, enumerate.
    IntPtr desk=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0xcf,IntPtr.Zero);
    if(desk==IntPtr.Zero)throw new Win32Exception();
    try{
      var si=new StartupInfo{cb=Marshal.SizeOf(typeof(StartupInfo)),lpDesktop=name};
      ProcessInfo pi;
      if(!CreateProcess(path,new StringBuilder("\""+path+"\" --auto --local-window"),IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,Path.GetDirectoryName(path),ref si,out pi))throw new Win32Exception();
      CloseHandle(pi.thread);
      try{
        var result=WaitForSingleObject(pi.process,45000);uint code;
        if(result!=0||!GetExitCodeProcess(pi.process,out code))throw new Exception("Wait result "+result+" for test PID "+pi.pid);
        return code;
      }finally{ CloseHandle(pi.process); }
    }finally{CloseDesktop(desk);}
  }
}
}
'@
}
function Invoke-LocalControlTest([ValidateSet('Lab','Pipeline')][string]$TestName) {
 $path = (Get-Item -LiteralPath (Join-Path $PSScriptRoot "..\build\isolated\VoiceButton.$TestName.exe")).FullName
 if ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($path)).Contains('SendInput')) {
   throw "Refusing to run $TestName with a system input import"
 }
 $start = Get-Date
 $code = [VoiceButton.LocalControlRun]::Run($path)
 Write-Output "$TestName Exit=$code"
 $report = Get-Item -LiteralPath "$path.local.txt"
 if ($report.LastWriteTime -lt $start) {throw 'No fresh report'}
 $result = Get-Content -LiteralPath $report.FullName -Encoding UTF8 -Raw
 Write-Output $result
 if ($code -ne 0 -or !$result.StartsWith('LOCAL WINDOW (simulated foreground) ')) {
   throw "$TestName offline controls failed"
 }
}

Invoke-LocalControlTest -TestName Lab
Invoke-LocalControlTest -TestName Pipeline

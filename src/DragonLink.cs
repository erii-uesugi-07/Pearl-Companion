using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Run once per interactive Windows session. Only inspect window and package metadata.
static class DragonLink {
    const string Instance=@"Local\PearlLink_PearlPublicV1";
    const string Stop=@"Local\PearlLinkStop_PearlPublicV1";
    const string Pause=@"Local\PearlContextPause_PearlPublicV1";
    static readonly string Folder=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Pet=Path.Combine(Folder,"Pearl.exe");
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string name);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,int what);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int GetPackageFamilyName(IntPtr p,ref int length,StringBuilder family);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool QueryFullProcessImageName(IntPtr p,int flags,StringBuilder image,ref int length);

    static bool IsChatGPT(IntPtr h){
        uint pid;
        if(GetWindowThreadProcessId(h,out pid)==0)return false;
        IntPtr p=OpenProcess(0x1000,false,pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if(p==IntPtr.Zero)return false;
        try{
            var name=new StringBuilder(1024);
            int n=name.Capacity;
            if(GetPackageFamilyName(p,ref n,name)!=0||name.ToString()!="OpenAI.Codex_2p2nqsd0c76g0")return false;
            n=name.Capacity;
            return QueryFullProcessImageName(p,0,name,ref n)
                && (name.ToString().EndsWith(@"\app\ChatGPT.exe",StringComparison.OrdinalIgnoreCase)
                ||name.ToString().EndsWith(@"\app\Codex.exe",StringComparison.OrdinalIgnoreCase));
        } finally {CloseHandle(p);}
    }
    internal static bool Open(){
        // Minimized windows retain WS_VISIBLE. Tray icons and background processes do not.
        IntPtr h=IntPtr.Zero;
        for(int i=0;i<1024;i++){
            h=FindWindowEx(IntPtr.Zero,h,"Chrome_WidgetWin_1",null);
            if(h==IntPtr.Zero)break;
            if(!IsWindowVisible(h)||GetWindow(h,4)!=IntPtr.Zero)continue;
            int ex=GetWindowLong(h,-20);
            if((ex&0x08000080)!=0)continue; // WS_EX_NOACTIVATE or WS_EX_TOOLWINDOW
            if((ex&0x40000)==0&&(GetWindowLong(h,-16)&0x20000)==0)continue;
            if(IsChatGPT(h))return true;
        }
        return false;
    }
    static bool Signal(string name){
        EventWaitHandle handle;
        if(!EventWaitHandle.TryOpenExisting(name,out handle))return false;
        using(handle)return handle.Set();
    }
    static bool PetRunning(){
        EventWaitHandle handle;
        if(!EventWaitHandle.TryOpenExisting(Pause,out handle))return false;
        handle.Dispose();return true;
    }
    // Follow transitions, so choosing Exit from the pet menu lasts until the next opening.
    internal sealed class Session {
        bool linked;
        int missed;
        internal void Poll(bool open){
            if(open){
                missed=0;
                if(linked)return;
                if(!PetRunning()){
                    using(var p=Process.Start(new ProcessStartInfo(Pet,"--follow"){
                        WorkingDirectory=Folder,UseShellExecute=false
                    })){
                        if(p==null)return;
                    }
                }
                linked=true;
            }else if(linked&&++missed>=3){
                if(Signal(Pause)){
                    // Allow for the app being reopened as the previous instance shuts down.
                    for(int i=0;i<30&&PetRunning();i++)Thread.Sleep(100);
                }
                linked=false;missed=0;
            }
        }
    }
    static int Main(string[] args){
        if(args.Length==1&&args[0]=="--check")return Open()?0:1;
        if(args.Length==1&&args[0]=="--stop"){Signal(Stop);return 0;}
        bool fresh;
        using(var mutex=new Mutex(true,Instance,out fresh)){
            if(!fresh)return 0;
            using(var quit=new EventWaitHandle(false,EventResetMode.AutoReset,Stop)){
                var session=new Session();
                do{
                    if(!File.Exists(Pet))return 2;
                    try{session.Poll(Open());}
                    catch(System.ComponentModel.Win32Exception){if(quit.WaitOne(5000))break;}
                }while(!quit.WaitOne(550));
            }
        }
        return 0;
    }
}

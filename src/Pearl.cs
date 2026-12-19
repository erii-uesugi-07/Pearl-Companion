using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Runtime.InteropServices;

[assembly: System.Reflection.AssemblyTitle("Pearl Companion")]
[assembly: System.Reflection.AssemblyVersion("0.1.1.0")]
class Pearl {
    public class Row {
        public string id,title,date,stage,note;
        public int used,limit,window;
    }
    public class Status {
        public int count;
        public string error;
        public Row[] items;
    }
    static string dir=AppDomain.CurrentDomain.BaseDirectory;
    static string data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PearlCompanion","Settings");
    static bool alerts=true, motion=true, connected, demo;
    static string permission { get { return Path.Combine(data,"monitor.enabled"); } }
    static JavaScriptSerializer json=new JavaScriptSerializer();
    static Mutex gate;
    static EventWaitHandle wake,pause;
    static bool follow;
    static Window pet,card,bubble;
    static Slider sizeSlider;
    const double normalSize=164;
    static Process child;
    static Status state;
    static Row row;
    static string greeting="今天也陪着你。";static string pinned="",hold="";
    static bool shutting,straight;
    static DispatcherTimer refresh;
    static string F(string file){return Path.Combine(dir,file);}
    static T find<T>(string name) where T:FrameworkElement {return (T)(pet.FindName(name)??card.FindName(name)??bubble.FindName(name));}
    static TextBlock txt(string name){return find<TextBlock>(name);}
    static Button btn(string name){return find<Button>(name);}
    static SolidColorBrush brush(string color){return (SolidColorBrush)new BrushConverter().ConvertFromString(color);}
    static Window load(string name){using(var f=File.OpenRead(F(name+".xaml")))return (Window)XamlReader.Load(f);}
    static string pct(Row r){return r.limit>0&&r.used>0?Math.Round(r.used*100.0/r.limit).ToString()+"%":"—";}
    static void updateAlerts(){
        btn("Alerts").Background=brush(alerts?"#8358BB":"#ABC1C2");
        find<System.Windows.Shapes.Ellipse>("Knob").HorizontalAlignment=alerts?HorizontalAlignment.Right:HorizontalAlignment.Left;
    }
    static void show(Status s){
        updateAlerts();
        if(s==null || s.error!=null || s.items==null || s.items.Length==0){
            state=null;row=null;find<Border>("Badge").Visibility=Visibility.Collapsed;
            txt("Pct").Text="待连接";txt("Which").Text=connected?"等待本地对话":"陪伴模式 · 尚未读取对话";
            txt("Hello").Text="今天也陪着你。";
            find<Grid>("Body").ToolTip="三连击打开面板 · 右键设置";
            btn("Choose").ToolTip=null;txt("Note").ToolTip=null;
            find<System.Windows.Shapes.Ellipse>("StatusLed").Fill=brush("#AB9DC4");
            txt("Note").Text=(s==null?null:s.error)??(connected?"请在 Codex 里打开一个对话":"连接后可查看本机 Codex 上下文用量");
            txt("Total").Text=txt("Fraction").Text="—";txt("Limit").Text="";find<FrameworkElement>("Gem").Visibility=Visibility.Hidden;txt("Capacity").Text=txt("Wait").Text="";
            find<Border>("Bar").Width=0;btn("Go").IsEnabled=!connected||child==null||child.HasExited;
            txt("GoText").Text=!connected?"连接本机 Codex":btn("Go").IsEnabled?"重新连接":"等待 Codex";
            btn("Choose").IsEnabled=false;return;
        }
        btn("Choose").IsEnabled=true;
        state=s;
        Row r=s.items.FirstOrDefault(x=>x.id==(pinned==""?hold:pinned));
        if(r==null){pinned="";hold="";r=s.items[0];}
        row=r;
        bool copy=r.stage=="copy",run=r.stage=="working";
        txt("Hello").Text=r.note.StartsWith("压缩完成")?"整理好啦！":run?"正在整理哦。":demo?"预览模式 · 示例数据":greeting;bool warm=r.limit>0&&r.used>=r.limit*.9;
        string color=run?"#66C4FF":warm?"#FFCA69":"#75E7C2";
        txt("Pct").Text=run?"压缩中":s.count>0?"压缩中":pct(r);
        find<System.Windows.Shapes.Ellipse>("Dot").Fill=brush(color);
        find<Border>("Badge").Visibility=s.count>0||badge||(alerts&&warm)?Visibility.Visible:Visibility.Collapsed;
        string help="今天也陪着你。"+Environment.NewLine+r.title+"  ·  "+pct(r)+"\n"+r.note+"\n单击互动 · 三连击开关面板 · 右键菜单\nCtrl + 滚轮调节大小";
        find<Grid>("Body").ToolTip=help;
        txt("Which").Text=r.title;
        btn("Choose").ToolTip=r.date+"  ·  "+r.id.Substring(r.id.Length-6)+"\n"+r.title;
        txt("Total").Text=r.used.ToString("N0");txt("Limit").Text="/ "+r.limit.ToString("N0");
        txt("Fraction").Text=pct(r);
        find<Border>("Bar").Width=r.limit==0?0:Math.Min(301,r.used*301.0/r.limit);
        var gem=find<System.Windows.Shapes.Ellipse>("Gem");
        gem.Margin=new Thickness(clamp(find<Border>("Bar").Width-6,0,288),0,0,0);
        gem.Visibility=r.used>0?Visibility.Visible:Visibility.Hidden;
        gem.Fill=brush(warm?"#DB9B4F":"#9E78EB");
        find<System.Windows.Shapes.Ellipse>("StatusLed").Fill=brush(warm?"#DCA251":run?"#9269DD":"#44B49B");
        txt("Capacity").Text=r.window>0?"窗口 "+(r.window/1000.0).ToString("0.#")+"k":"窗口 —";
        txt("Wait").Text="更新 "+r.date;
        txt("Note").Text=r.note;txt("Note").ToolTip=r.note;
        txt("GoText").Text=demo?"演示模式":run?"正在压缩…":copy?"复制 /compact":"压缩上下文";
        btn("Go").IsEnabled=!demo&&s.count==0&&(copy||r.used>0);
    }
    static void connect(){
        if(demo||child!=null&&!child.HasExited)return;
        if(!connected){
            if(MessageBox.Show(card,"允许龙娘通过本机 Codex 读取最近会话标题、用量和状态吗？\n\n会读取本地数据库和会话日志，调用 Codex 客户端确认账号。不会自动压缩。可在右键菜单断开连接。","连接本机 Codex",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            File.WriteAllText(permission,"1");connected=true;
        }
        try{start();show(new Status{error="正在读取本地对话…"});}
        catch(Exception){show(new Status{error="启动失败，请检查运行环境是否解压完整"});}
    }
    static void disconnect(){
        if(state!=null&&state.count>0){MessageBox.Show("请等当前压缩结束后再断开。");return;}
        File.Delete(permission);connected=false;
        var old=child;child=null;
        if(old!=null&&!old.HasExited)old.StandardInput.Close();
        pinned=hold="";show(null);
    }
    static void act(){
        if(demo)return;
        if(row==null){connect();return;}
        var target=row;
        if(target.stage=="copy"){
            try{Clipboard.SetText("/compact");txt("Note").Text="已复制，请在目标对话粘贴并发送";}
            catch(ExternalException){txt("Note").Text="剪贴板被占用，请手动输入 /compact";}
            return;
        }
        if(target.stage!="ready"||state.count>0)return;
        if(MessageBox.Show(card,"确认压缩以下对话？\n\n"+target.title+"\n"+target.date+"   ·   "+target.id.Substring(target.id.Length-6)+"\n\n将调用 Codex，可能消耗额度。压缩后部分上下文细节会被摘要替代。","手动压缩",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(row==null||row.id!=target.id||row.stage!="ready")return;
        pinned=target.id;send("manual",target.id,false);btn("Go").IsEnabled=false;
    }
    static void send(string cmd,string id,bool value){
        if(child==null||child.HasExited)return;
        try{child.StandardInput.WriteLine(json.Serialize(new{cmd=cmd,id=id,value=value}));child.StandardInput.Flush();}
        catch(IOException){show(new Status{error="服务已断开"});}
    }
    static void start(){
        var p=new Process();
        string py=F(@"runtime\python.exe");
        p.StartInfo=new ProcessStartInfo(py,"-I -u \""+F("engine.py")+"\" run"){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=dir,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        p.StartInfo.EnvironmentVariables.Remove("CODEX_THREAD_ID");
        p.StartInfo.EnvironmentVariables["NoDefaultCurrentDirectoryInExePath"]="1";
        p.EnableRaisingEvents=true;
        p.OutputDataReceived+=(o,e)=>{
            if(String.IsNullOrWhiteSpace(e.Data))return;
            try{
                var s=json.Deserialize<Status>(e.Data);
                pet.Dispatcher.BeginInvoke(new Action(()=>{
                    if(p!=child)return;
                    show(s);
                }));
            }catch(Exception){
                pet.Dispatcher.BeginInvoke(new Action(()=>{if(p==child)show(new Status{error="无法解析对话数据"});}));
            }
        };
        p.Exited+=(o,e)=>pet.Dispatcher.BeginInvoke(new Action(()=>{
            if(p==child&&!shutting)show(new Status{error="监测已断开，右键可重新连接"});
        }));
        p.Start();child=p;p.BeginOutputReadLine();p.BeginErrorReadLine();
    }
    static MenuItem item(ContextMenu m,string label,Action action,bool active=false){
        var it=new MenuItem{Header=label,IsChecked=active,Padding=new Thickness(7,5,7,5)};
        it.Click+=(o,e)=>action();m.Items.Add(it);return it;
    }
    static ContextMenu menu(FrameworkElement relative){
        return new ContextMenu{PlacementTarget=relative,FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=13,MaxHeight=460,MaxWidth=380};
    }
    static void select(){
        if(state==null)return;
        var m=menu(btn("Choose"));
        item(m,"跟随最近活动的对话",()=>{pinned="";hold="";show(state);hold=row.id;},pinned=="");
        m.Items.Add(new Separator());
        foreach(var x in state.items){
            Row r=x;
            string label=(r.stage=="ready"?"":"● ")+r.title.Substring(0,Math.Min(r.title.Length,21))+"    "+r.date;
            item(m,label,()=>{if(state!=null){pinned=r.id;show(state);}},pinned==r.id);
            ((MenuItem)m.Items[m.Items.Count-1]).ToolTip=r.title+"\n"+r.id;
        }
        m.IsOpen=true;
    }

    static double clamp(double val,double min,double max){return Math.Max(min,Math.Min(max,val));}
    static void position(){
        Rect a=SystemParameters.WorkArea;
        double x=pet.Left+pet.Width/2-card.Width/2,y=pet.Top+pet.Height/2-card.Height/2;
        if(pet.Left+pet.Width/2<a.Left+a.Width/2)x=pet.Left+pet.Width-15;
        else x=pet.Left-card.Width+15;
        card.Left=clamp(x,a.Left,a.Right-card.Width);card.Top=clamp(y,a.Top,a.Bottom-card.Height);
    }
    static void reveal(){greeting=new[]{"今天也陪着你。","今天辛苦啦。","要整理对话吗？","我来帮忙啦。"}[rng.Next(4)];if(state!=null)show(state);
        if(pinned==""&&row!=null)hold=row.id;
        position();card.Show();card.Activate();
    }
    static void fold(){card.Hide();hold="";if(state!=null)show(state);}
    static void quit(){
        if(state!=null&&state.count>0&&MessageBox.Show("已提交的压缩会继续完成。确定退出吗？","龙娘",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        shutdown();
    }
    static void shutdown(){
        if(shutting)return;
        shutting=true;
        if(child!=null&&!child.HasExited){
            try{
                child.StandardInput.Close();
            }catch(IOException){}
        }
        Application.Current.Shutdown();
    }
    const string SponsorUrl="https://afdian.com/a/eriyalab";
    static void openSponsor(string url){
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
        catch(System.ComponentModel.Win32Exception){
            MessageBox.Show("未能启动浏览器。可以手动访问爱发电主页。\n"+url,"Pearl Companion");
        }
    }
    static void options(){buildOptions(openSponsor).IsOpen=true;}
    static ContextMenu buildOptions(Action<string> visit){
        var m=menu(pet);
        m.MaxHeight=Math.Min(680,SystemParameters.WorkArea.Height);
        item(m,"查看上下文",reveal);
        item(m,"调节大小…  "+txt("SizeText").Text,()=>{reveal();sizeSlider.Focus();});
        string[] names={"自由摆放","挂在左边","挂在右边","挂在上边","挂在下边"};
        for(int i=0;i<5;i++){int side=i;item(m,names[i],()=>dock(side),side==edge);}
        m.Items.Add(new Separator());
        item(m,"始终正向",()=>{straight=!straight;pose();save();},straight);
        item(m,"显示用量标签",()=>{badge=!badge;if(state!=null)show(state);save();},badge);
        item(m,"始终置顶",()=>{pet.Topmost=!pet.Topmost;save();},pet.Topmost);
        foreach(int n in new[]{70,100,130}){
            int percent=n;item(m,n==70?"小号":n==100?"中号":"大号",()=>sizeSlider.Value=percent,sizeSlider.Value==percent);
        }
        item(m,"轻柔呼吸",()=>{motion=!motion;breathe();save();},motion);
        if(!demo){
            if(connected)item(m,"断开 Codex",disconnect);
            if(child==null||child.HasExited)item(m,connected?"重新连接":"连接本机 Codex",connect);
        }
        item(m,"使用说明",()=>Process.Start(Path.Combine(Environment.SystemDirectory,"notepad.exe"),"\""+F("使用说明.txt")+"\""));
        var support=item(m,"♡ 请作者喝杯奶茶",()=>visit(SponsorUrl));
        support.Foreground=brush("#7545B5");
        support.ToolTip="自愿赞助，全部功能免费。点击前往爱发电。\n"+SponsorUrl;
        m.Items.Add(new Separator());item(m,"退出龙娘助手",quit);
        return m;
    }

    static int edge=2;
    static bool badge,pressing;
    static Transform posture(int edge,double size){
        double a=straight?0:edge==1?56:edge==2?-56:edge==3?180:0;
        var g=new TransformGroup();
        if(!straight&&(edge==1||edge==2)){
            g.Children.Add(new ScaleTransform(edge==1?-.82:.82,.82));
            g.Children.Add(new RotateTransform(a));
            g.Children.Add(new TranslateTransform(size*(edge==1?-.19:.19),-size*.042));
        } else g.Children.Add(new RotateTransform(a));
        return g;
    }
    static void breathe(){
        var grid=find<Grid>("Breath");
        var scale=new ScaleTransform();
        grid.RenderTransform=scale;
        if(!motion||!SystemParameters.ClientAreaAnimation)return;
        var breath=new DoubleAnimation(1,.984,TimeSpan.FromSeconds(2.35)){
            AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,
            EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}};
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,breath);
    }
    static BitmapSource face,extended;
    static void pose(){
        var dragon=find<Image>("Dragon");
        bool side=!straight&&(edge==1||edge==2)&&extended!=null;
        double ratio=side?(double)extended.PixelHeight/extended.PixelWidth:1;
        dragon.Source=side?extended:face;
        // Extend below the square before rotation, keeping the spring pivot at the shoulders.
        dragon.Margin=new Thickness(0,0,0,pet.Width*(1-ratio));
        dragon.RenderTransformOrigin=new Point(.5,.96/ratio);
        find<Grid>("Pose").RenderTransform=posture(edge,pet.Width);
        if(bubble.IsVisible)placeBubble();
    }
    static double pixels(double percent){return Math.Round(normalSize*percent/100);}
    static void setupSize(){
        sizeSlider=find<Slider>("SizeSlider");
        sizeSlider.Value=Math.Round(100*pet.Width/normalSize);
        txt("SizeText").Text=sizeSlider.Value+"%";
        sizeSlider.ValueChanged+=(o,e)=>{
            txt("SizeText").Text=e.NewValue+"%";
            double old=pet.Width,size=pixels(e.NewValue);
            double x=pet.Left+(old-size)/2,y=pet.Top+(old-size)/2;
            var a=SystemParameters.WorkArea;
            if(edge==1)x=a.Left;
            if(edge==2)x=a.Right-size;
            if(edge==3)y=a.Top;
            if(edge==4)y=a.Bottom-size;
            pet.Width=pet.Height=size;
            move(x,y);pose();
            if(!sizeSlider.IsMouseCaptureWithin)finishResize();
        };
        sizeSlider.LostMouseCapture+=(o,e)=>finishResize();
        btn("DefaultSize").Click+=(o,e)=>sizeSlider.Value=100;
        find<Grid>("Body").MouseWheel+=(o,e)=>{
            if((Keyboard.Modifiers&ModifierKeys.Control)==0||pressing)return;
            clicks=0;
            sizeSlider.Value=clamp(sizeSlider.Value+5*Math.Sign(e.Delta),sizeSlider.Minimum,sizeSlider.Maximum);
            e.Handled=true;
        };
    }
    static void finishResize(){
        if(card.IsVisible)position();
        save();
    }
    static int nearest(Rect a,double x,double y,double w){
        double[] gap={32,x-a.Left,a.Right-x-w,y-a.Top,a.Bottom-y-w};
        return Array.IndexOf(gap,gap.Min());
    }
    static void dock(int side){
        var a=SystemParameters.WorkArea;
        edge=side;double x=pet.Left,y=pet.Top;
        if(side==1)x=a.Left;
        if(side==2)x=a.Right-pet.Width;
        if(side==3)y=a.Top;
        if(side==4)y=a.Bottom-pet.Height;
        if(side==0&&nearest(a,x,y,pet.Width)!=0){
            x=clamp(x,a.Left+44,a.Right-pet.Width-44);y=clamp(y,a.Top+44,a.Bottom-pet.Height-44);
        }
        move(x,y);pose();if(card.IsVisible)position();save();
    }
    static DoubleAnimationUsingKeyFrames spring(double current,bool vertical,bool down){
        var b=new DoubleAnimationUsingKeyFrames();
        double[] values=down?new[]{current,vertical?.884:1.055}:new[]{current,vertical?1.046:.979,vertical?.987:1.008,1};
        int[] times=down?new[]{0,88}:new[]{0,123,222,318};
        for(int i=0;i<values.Length;i++)b.KeyFrames.Add(new EasingDoubleKeyFrame(values[i],KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(times[i])),
            new SineEase{EasingMode=i==1?EasingMode.EaseOut:EasingMode.EaseInOut}));
        return b;
    }
    static Random rng=new Random();
    static double strokeX;
    static int strokeTime,strokeDirection,strokes;
    static bool petHead(double x,int now){
        if(strokeTime==0||unchecked((uint)(now-strokeTime))>650){
            strokes=strokeDirection=0;strokeX=x;strokeTime=now;return false;
        }
        double dx=x-strokeX;
        if(Math.Abs(dx)<.10)return false;
        strokeTime=now;strokeX=x;
        if(Math.Sign(dx)==strokeDirection)return false;
        strokeDirection=Math.Sign(dx);
        if(++strokes<3)return false;
        strokeTime=0;return true;
    }
    static int clicks,lastClick;
    static void clickPet(int timestamp,int roll){
        if(unchecked((uint)(timestamp-lastClick))>500)clicks=0;
        lastClick=timestamp;
        if(++clicks==3){
            clicks=0;
            if(card.IsVisible)fold();else reveal();
            return;
        }
        if(roll<25)wonder(0);
        else if(roll<70)wonder(1+(roll-25)/15);
    }
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")]static extern int SetWindowLong(IntPtr hwnd,int index,int value);
    static void setupBubble(){
        // A separate click-through surface gives the tail room outside the pet.
        bubble.SourceInitialized+=(o,e)=>{
            var h=new System.Windows.Interop.WindowInteropHelper(bubble).Handle;
            const int exStyle=-20,transparent=0x20,noActivate=0x08000000;
            SetWindowLong(h,exStyle,GetWindowLong(h,exStyle)|transparent|noActivate);
        };
    }
    static bool placeBubble(){
        Rect a=SystemParameters.WorkArea;
        double s=clamp(Math.Pow(pet.Width/normalSize,.65),.9,1.55);
        bubble.Width=Math.Round(126*s);bubble.Height=Math.Round(116*s);
        double cx=pet.Left+pet.Width/2;
        bool left=cx>a.Left+a.Width/2;
        bool below=pet.Top-a.Top<bubble.Height-6*s;
        double dx=Math.Min(.14*pet.Width,Math.Max(0,(pet.Width-104*s)/2));
        double x=cx+(left?-dx:dx)-bubble.Width/2;
        double y=below?pet.Top+pet.Height-9*s:pet.Top-bubble.Height+9*s;
        bubble.Left=clamp(x,a.Left,a.Right-bubble.Width);
        bubble.Top=clamp(y,a.Top,a.Bottom-bubble.Height);
        bubble.Topmost=pet.Topmost;
        find<Canvas>("Shell").RenderTransform=new ScaleTransform(left?-1:1,below?-1:1);
        find<Grid>("Expression").Margin=new Thickness(0,below?38:12,0,0);
        find<Grid>("Thought").RenderTransformOrigin=new Point(.5,below?.3:.7);
        return below;
    }
    static void expression(int which){
        var mood=txt("Mood");
        mood.Text=new[]{"?","✦","♥","Zzz"}[which];
        mood.FontFamily=new FontFamily(which==1||which==2?"Segoe UI Symbol":"Segoe UI");
        mood.FontSize=new[]{33,36,35,25}[which];
        mood.Margin=new Thickness(0,0,0,which==0?17:3);
        mood.Foreground=brush(new[]{"#734FC3","#E7A027","#EC6094","#697AC4"}[which]);
        find<StackPanel>("Thinking").Visibility=which==0?Visibility.Visible:Visibility.Collapsed;
    }
    static void wonder(int which){
        expression(which);
        bool below=placeBubble();
        var mood=txt("Mood");
        var drift=new TranslateTransform();var turn=new RotateTransform();
        var transforms=new TransformGroup();transforms.Children.Add(drift);transforms.Children.Add(turn);
        mood.RenderTransform=transforms;
        if(which==1)turn.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(-40,140,TimeSpan.FromSeconds(1.25)){
            EasingFunction=new SineEase{EasingMode=EasingMode.EaseOut}});
        if(which==2)drift.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(4,-4,TimeSpan.FromSeconds(.48)){AutoReverse=true,RepeatBehavior=new RepeatBehavior(2)});
        if(which==3)turn.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(-12,12,TimeSpan.FromSeconds(.58)){AutoReverse=true,RepeatBehavior=new RepeatBehavior(2)});
        if(which==0){
            turn.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(-10,9,TimeSpan.FromSeconds(.34)){AutoReverse=true,RepeatBehavior=new RepeatBehavior(3)});
            for(int i=0;i<3;++i){
                var dot=find<FrameworkElement>("Pause"+(i+1));
                dot.Opacity=.2;
                dot.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.2,1,TimeSpan.FromSeconds(.31)){
                    BeginTime=TimeSpan.FromSeconds(.24+i*.13),AutoReverse=true,RepeatBehavior=new RepeatBehavior(3)});
            }
        }
        var thought=find<Grid>("Thought");
        thought.Opacity=0;
        double dir=below?-1:1;
        var move=new TranslateTransform();var zoom=new ScaleTransform();
        var group=new TransformGroup();group.Children.Add(zoom);group.Children.Add(move);
        thought.RenderTransform=group;
        var alpha=new DoubleAnimationUsingKeyFrames();
        var scale=new DoubleAnimationUsingKeyFrames();
        foreach(var pt in new[]{new[]{0,.0,.55},new[]{.16,1,1.05},new[]{.29,1,1},new[]{1.76,1,1},new[]{2.15,0,.88}}){
            var k=KeyTime.FromTimeSpan(TimeSpan.FromSeconds(pt[0]));
            alpha.KeyFrames.Add(new LinearDoubleKeyFrame(pt[1],k));
            scale.KeyFrames.Add(new LinearDoubleKeyFrame(pt[2],k));
        }
        alpha.Completed+=(o,e)=>{bubble.Hide();ToolTipService.SetIsEnabled(find<Grid>("Body"),true);};
        thought.BeginAnimation(UIElement.OpacityProperty,alpha);
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty,scale);zoom.BeginAnimation(ScaleTransform.ScaleYProperty,scale);
        move.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(dir*7,dir*(-4),TimeSpan.FromSeconds(2.15)){
            EasingFunction=new SineEase{EasingMode=EasingMode.EaseOut}});
        ToolTipService.SetIsEnabled(find<Grid>("Body"),false);
        if(!bubble.IsVisible)bubble.Show();
    }
    static void press(bool down){
        if(pressing==down)return;
        pressing=down;
        var img=find<Image>("Dragon");
        ScaleTransform g=(ScaleTransform)img.RenderTransform;
        if(g.IsFrozen){g=g.Clone();img.RenderTransform=g;}
        g.BeginAnimation(ScaleTransform.ScaleXProperty,spring(g.ScaleX,false,down));
        g.BeginAnimation(ScaleTransform.ScaleYProperty,spring(g.ScaleY,true,down));
    }
    static BitmapImage loadArt(string file){
        var b=new BitmapImage();
        b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.UriSource=new Uri(F(file));b.EndInit();
        b.Freeze();return b;
    }
    static void art(){
        var b=loadArt("gpt-dragon-niang-bust.png");
        face=new CroppedBitmap(b,new Int32Rect(0,0,b.PixelWidth,b.PixelHeight-11));
        face.Freeze();
        const string sideArt="gpt-dragon-niang-extended.png";
        if(File.Exists(F(sideArt)))extended=loadArt(sideArt);
        find<Image>("Portrait").Source=face;pose();
    }
    static void move(double x,double y){
        var a=SystemParameters.WorkArea;
        pet.Left=Math.Max(a.Left,Math.Min(a.Right-pet.Width,x));pet.Top=Math.Max(a.Top,Math.Min(a.Bottom-pet.Height,y));
    }
    static void save(){
        if(demo)return;
        File.WriteAllText(Path.Combine(data,"place.json"),json.Serialize(new[]{pet.Left,pet.Top,(double)edge,pet.Topmost?1.0:0,straight?1.0:0,pet.Width,badge?1.0:0,alerts?1.0:0,motion?1.0:0}));
    }
    static void init(){
        var area=SystemParameters.WorkArea;
        move(area.Right-pet.Width,area.Top+area.Height*.28);
        try{
            var pos=json.Deserialize<double[]>(File.ReadAllText(Path.Combine(data,"place.json")));
            if(pos.Length==9){
                alerts=pos[7]>0;motion=pos[8]>0;
                edge=(int)clamp(pos[2],0,4);pet.Topmost=pos[3]>0;straight=pos[4]>0;badge=pos[6]>0;
                pet.Width=pet.Height=clamp(pos[5],pixels(60),pixels(200));move(pos[0],pos[1]);
            }
        }catch(Exception){}
        setupSize();
        var grid=find<Grid>("Body");
        Point down=new Point(),origin=new Point();bool moved=false;
        grid.MouseLeftButtonDown+=(o,e)=>{down=pet.PointToScreen(e.GetPosition(pet));origin=new Point(pet.Left,pet.Top);moved=false;if(grid.CaptureMouse())press(true);};
        grid.MouseMove+=(o,e)=>{
            if(e.LeftButton==MouseButtonState.Released&&!bubble.IsVisible){
                var dragon=find<Image>("Dragon");
                Point p=e.GetPosition(dragon);
                double width=dragon.ActualWidth;
                if(p.Y<width*.57&&p.Y>width*.13&&p.X>width*.13&&p.X<width*.87){
                    if(petHead(p.X/width,e.Timestamp))wonder(2);
                }else strokeTime=0;
                return;
            }
            if(!grid.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
            Vector d=pet.PointToScreen(e.GetPosition(pet))-down;
            if(!moved&&d.Length<5)return;
            if(!moved){moved=true;clicks=0;bubble.Hide();ToolTipService.SetIsEnabled(grid,true);edge=0;pose();fold();}
            d=PresentationSource.FromVisual(pet).CompositionTarget.TransformFromDevice.Transform(d);
            move(origin.X+d.X,origin.Y+d.Y);
        };
        grid.MouseLeftButtonUp+=(o,e)=>{
            if(!grid.IsMouseCaptured)return;
            press(false);grid.ReleaseMouseCapture();
            if(moved)dock(nearest(SystemParameters.WorkArea,pet.Left,pet.Top,pet.Width));
            else clickPet(e.Timestamp,rng.Next(100));
        };
        grid.LostMouseCapture+=(o,e)=>press(false);
        grid.MouseRightButtonUp+=(o,e)=>{clicks=0;options();};
        btn("Fold").Click+=(o,e)=>fold();
        btn("Choose").Click+=(o,e)=>select();
        btn("Alerts").Click+=(o,e)=>{alerts=!alerts;show(state);save();};
        btn("Go").Click+=(o,e)=>act();
        card.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape)fold();};
        card.Closing+=(o,e)=>{if(!shutting){e.Cancel=true;fold();}};
        pet.Closing+=(o,e)=>{if(!shutting){e.Cancel=true;pet.Dispatcher.BeginInvoke(new Action(quit));}};
        bool first=!File.Exists(Path.Combine(data,"place.json"));
        dock(edge);pet.Show();breathe();
        connected=!demo&&File.Exists(permission);
        if(demo)show(sample());else if(connected)connect();else show(null);
        if(first||demo)reveal();
        refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(650)};
        refresh.Tick+=(o,e)=>{
            if(pause.WaitOne(0))shutdown();
            else if(wake.WaitOne(0))reveal();
        };refresh.Start();
    }
    static void test(){
        var a=new Rect(0,0,1000,800);
        if(nearest(a,0,300,160)!=1||nearest(a,840,300,160)!=2||nearest(a,350,0,160)!=3||nearest(a,350,640,160)!=4||nearest(a,350,320,160)!=0)throw new Exception("edge");
        show(new Status{items=new[]{new Row{id="test000",title="临时测试",used=120,limit=150000,window=475000,note="可以压缩",stage="ready"}}});
        data=F("test-state");Directory.CreateDirectory(data);
        foreach(var w in new[]{pet,card,bubble}){w.Opacity=0;w.ShowActivated=false;}
        var area=SystemParameters.WorkArea;
        move(area.Left+area.Width/2,area.Top+area.Height/2);
        setupSize();pet.Show();card.Show();card.UpdateLayout();
        string visited=null;
        var optionsMenu=buildOptions(url=>visited=url);
        if(visited!=null)throw new Exception("unexpected navigation");
        var support=optionsMenu.Items.OfType<MenuItem>().Single(x=>Equals(x.Header,"♡ 请作者喝杯奶茶"));
        support.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if(visited!="https://afdian.com/a/eriyalab")throw new Exception("sponsor URL");
        var track=(System.Windows.Controls.Primitives.Track)sizeSlider.Template.FindName("PART_Track",sizeSlider);
        if(track==null||track.ActualWidth<120)throw new Exception("slider track");
        for(int side=0;side<=4;++side){
            move(area.Left+area.Width/2-82,area.Top+area.Height/2-82);
            dock(side);
            foreach(int percent in new[]{60,100,137,200,100}){
                sizeSlider.Value=percent;
                card.UpdateLayout();
                if(track.Value!=percent||pet.Width!=pixels(percent)||pet.Height!=pet.Width||txt("SizeText").Text!=percent+"%")throw new Exception("resize");
                if(side==1&&pet.Left!=area.Left||side==2&&pet.Left+pet.Width!=area.Right||side==3&&pet.Top!=area.Top||side==4&&pet.Top+pet.Height!=area.Bottom)throw new Exception("anchor");
                if(side==1||side==2){
                    pet.UpdateLayout();
                    var dragon=find<Image>("Dragon");
                    var corner=new Point(side==1?1:pet.Width-1,pet.Height-1);
                    var local=pet.TranslatePoint(corner,dragon);
                    if(local.Y>=dragon.ActualHeight)throw new Exception("side pose exposes portrait cut");
                }
                if(placeBubble()!=(side==3)||!area.Contains(new Rect(bubble.Left,bubble.Top,bubble.Width,bubble.Height)))throw new Exception("bubble");
                if(json.Deserialize<double[]>(File.ReadAllText(Path.Combine(data,"place.json")))[5]!=pet.Width)throw new Exception("size save");
            }
        }
        sizeSlider.Value=188;
        btn("DefaultSize").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(pet.Width!=normalSize)throw new Exception("reset");
        card.Hide();
        for(int roll=0;roll<100;roll++){
            clickPet(roll*1000,roll);
            clickPet(roll*1000+150,roll);
            if(card.IsVisible||child!=null)throw new Exception("single/double click opened panel");
        }
        clickPet(100000,90);
        if(card.IsVisible)throw new Exception("stale click counted");
        clickPet(100170,90);clickPet(100320,90);
        if(!card.IsVisible||clicks!=0)throw new Exception("triple click failed to open");
        clickPet(100470,90);clickPet(100620,90);
        if(!card.IsVisible)throw new Exception("double click closed panel");
        clickPet(100770,90);
        if(card.IsVisible||child!=null)throw new Exception("triple click failed to close");
        show(null);
        if(!btn("Go").IsEnabled||txt("GoText").Text!="连接本机 Codex")throw new Exception("offline");
        var sampleStatus=sample();sampleStatus.items[0].stage="copy";show(sampleStatus);
        if(txt("GoText").Text!="复制 /compact")throw new Exception("busy session");
        sampleStatus.items[0].used=140000;show(sampleStatus);
        if(!find<Border>("Badge").IsVisible)throw new Exception("usage alert");
        show(null);breathe();
        if(petHead(.2,100)||petHead(.5,160)||petHead(.3,210)||!petHead(.6,280))throw new Exception("petting");
        if(petHead(.2,300)||petHead(.5,1200)||petHead(.2,1280))throw new Exception("slow hover");
        var timeline=new System.Collections.Generic.List<double>();
        int step=0;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(45)};
        timer.Tick+=(o,e)=>{
            ++step;
            var trans=(ScaleTransform)find<Image>("Dragon").RenderTransform;
            timeline.Add(trans.ScaleY);
            if(step==3)press(false);
            if(step%10==6&&step<40){
                if(!bubble.IsVisible||find<Grid>("Thought").Opacity<.85||txt("Mood").Text!=new[]{"?","✦","♥","Zzz"}[step/10])throw new Exception("expression");
            }
            if(step%10==0&&step<40){edge=step/10+1;pose();wonder(step/10);}
            if(step>=84){
                timer.Stop();
                if(timeline.Min()>.93||timeline.Max()<1.01||Math.Abs(timeline.Last()-1)>.001)throw new Exception("spring");
                if(bubble.IsVisible||!ToolTipService.GetIsEnabled(find<Grid>("Body")))throw new Exception("bubble cleanup");
                File.WriteAllText(F("test-result.txt"),json.Serialize(new{min=timeline.Min(),max=timeline.Max(),end=timeline.Last(),sizes=25,expressions=4,sponsor=true}));Application.Current.Shutdown();
            }
        };
        timer.Start();press(true);wonder(0);
    }
    static FrameworkElement contents(Window w){
        var g=(FrameworkElement)w.Content;
        g.Resources=w.Resources;w.Content=null;
        return g;
    }
    static void draw(DrawingContext dc,FrameworkElement content,Rect rect){
        content.Measure(rect.Size);content.Arrange(new Rect(rect.Size));content.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)rect.Width*2,(int)rect.Height*2,192,192,PixelFormats.Pbgra32);
        bmp.Render(content);dc.DrawImage(bmp,rect);
    }
    static Status sample(){
        return new Status{items=new[]{new Row{id="1234567",title="月光花园 · 场景与交互设计",date="12/17 18:25",used=97624,limit=150000,window=475000,note="会话空闲，可手动压缩",stage="ready"}}};
    }
    static void label(DrawingContext dc,string title,double size,string font,string color,double x,double y){
        var text=new FormattedText(title,System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,new Typeface(font),size,brush(color),1.5);
        dc.DrawText(text,new Point(x,y));
    }
    static void preview(){
        show(sample());
        setupSize();
        var bg=new DrawingVisual();
        using(var dc=bg.RenderOpen()){
            dc.DrawRectangle(new LinearGradientBrush(brush("#F7F5FF").Color,brush("#C8B9F5").Color,35),null,new Rect(0,0,1080,600));
            dc.DrawEllipse(brush("#45FFFFFF"),null,new Point(920,490),310,310);
            dc.DrawEllipse(null,new Pen(brush("#CFFFFFFF"),1),new Point(920,490),325,325);
            dc.DrawGeometry(null,new Pen(brush("#AAFFFFFF"),1.4),Geometry.Parse("M-5 507 C280 300 548 715 1090 149 M-10 528 C315 287 590 725 1090 168"));
            foreach(var s in new[]{new[]{474,51,14},new[]{982,69,21},new[]{958,98,9},new[]{503,492,11},new[]{622,544,19},new[]{691,99,11}}){
                dc.PushTransform(new TranslateTransform(s[0],s[1]));
                dc.PushTransform(new ScaleTransform(s[2]/16.0,s[2]/16.0));
                dc.DrawGeometry(brush(s[2]<14?"#AF85E3":"#FFFFFF"),null,(Geometry)card.Resources["Twinkle"]);
                dc.Pop();dc.Pop();
            }
            label(dc,"WINDOWS    /    CODEX COMPANION",13,"Segoe UI Semibold","#69548F",500,71);
            label(dc,"Pearl",86,"Georgia","#352752",494,95);
            label(dc,"龙娘 · 上下文助手",25,"Microsoft YaHei UI Bold","#463569",501,209);
            label(dc,"看用量，摸摸头。",17,"Microsoft YaHei UI","#6F5C91",502,267);
            label(dc,"需要的时候，再整理对话。",17,"Microsoft YaHei UI","#6F5C91",502,296);
            draw(dc,contents(card),new Rect(47,42,card.Width,card.Height));
            dc.DrawImage(face,new Rect(688,218,409,405));
            expression(2);
            var thought=find<Grid>("Thought");thought.Opacity=1;
            find<Canvas>("Shell").RenderTransform=new ScaleTransform(-1,1);
            draw(dc,contents(bubble),new Rect(594,345,128,118));
        }
        var outp=new RenderTargetBitmap(1620,900,144,144,PixelFormats.Pbgra32);outp.Render(bg);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(outp));
        using(var f=File.Create(F("preview.png")))png.Save(f);
    }

    [STAThread]static void Main(string[] args){
        try{
            bool previewOnly=args.Contains("--preview"),testing=args.Contains("--test");
            demo=args.Contains("--demo");
            if(testing||previewOnly)data=F("test-state");
            Directory.CreateDirectory(data);
            if(!previewOnly&&!testing){
                follow=args.Contains("--follow");
                bool fresh;gate=new Mutex(true,@"Local\PearlContext_PearlPublicV1",out fresh);
                wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\PearlContextShow_PearlPublicV1");
                if(!fresh){if(!follow)wake.Set();return;}
                pause=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\PearlContextPause_PearlPublicV1");
            }
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            pet=load("Pearl");card=load("Panel");bubble=load("Bubble");setupBubble();art();
            if(previewOnly){preview();return;}
            if(testing){test();app.Run();return;}
            init();if(args.Contains("--wake"))reveal();app.Run();GC.KeepAlive(gate);
        }catch(Exception ex){
            if(args.Contains("--test")||args.Contains("--preview"))File.WriteAllText(F("test-error.txt"),ex.ToString());
            else MessageBox.Show("启动失败，请完整解压发行包，检查目录是否可写。","Pearl Companion");
            Environment.ExitCode=1;
        }
    }
}






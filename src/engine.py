"""Pearl · Codex context companion. All writes to chats go through Codex."""
import os, sys, json, sqlite3, subprocess, time, threading, queue, shutil
import re, datetime, tomllib, contextlib
from pathlib import Path
HOME = Path(os.environ.get("CODEX_HOME") or Path.home()/".codex").resolve()
HERE = Path(__file__).resolve().parent
NO_WIN = getattr(subprocess,"CREATE_NO_WINDOW",0)

class RpcError(Exception): pass
class Busy(Exception): pass

def codex_path():
    candidates=[os.environ.get("CODEX_APP_RUNTIME_CLI_PATH"),shutil.which("codex.exe")]
    for exe in candidates:
        if exe and Path(exe).is_absolute() and Path(exe).is_file() and Path(exe).name.lower()=="codex.exe":
            return exe
    ps=Path(os.environ['SystemRoot'])/'System32/WindowsPowerShell/v1.0/powershell.exe'
    try:
        path=subprocess.check_output([str(ps),'-NoProfile','-NonInteractive','-Command',
            "(Get-AppxPackage OpenAI.Codex | Select-Object -First 1).InstallLocation"],
            creationflags=NO_WIN,timeout=12).decode('mbcs').strip()
        exe=Path(path)/'app/resources/codex.exe'
        if path and exe.is_file():return str(exe)
    except (OSError,subprocess.SubprocessError):pass
    raise RpcError("未找到 Codex，请安装桌面版或设置 CLI 路径")

class Server:
    def __init__(self):
        exe=codex_path()
        self.p = subprocess.Popen([exe,"app-server","--stdio"],cwd=HERE,
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
            creationflags=NO_WIN)
        self.q = queue.Queue()
        self.seq = 0
        threading.Thread(target=self.pump,daemon=True).start()
        try:
            self.call("initialize",dict(clientInfo=dict(name="pearl_companion",title="Pearl Companion",version="0.1.1"),
                capabilities=dict(experimentalApi=True)))
            self.send(dict(method="initialized",params={}))
        except Exception:
            self.close()
            raise

    def pump(self):
        try:
            for line in self.p.stdout:
                try:self.q.put(json.loads(line))
                except ValueError:continue
        finally:self.q.put(None)

    def send(self,obj):
        self.p.stdin.write((json.dumps(obj)+"\n").encode())
        self.p.stdin.flush()

    def next(self,end):
        try:m=self.q.get(timeout=max(0,end-time.monotonic()))
        except queue.Empty:raise RpcError("等待 Codex 超时")
        if m is None:raise RpcError("Codex 服务已退出")
        if 'method' in m and 'id' in m:
            self.send(dict(id=m['id'],error=dict(code=-32601,message="No interactive actions supported")))
        return m

    def call(self,method,params,timeout=24,on_event=None):
        self.seq+=1
        self.send(dict(id=self.seq,method=method,params=params))
        end=time.monotonic()+timeout
        while True:
            m=self.next(end)
            if m.get('id')!=self.seq or 'method' in m:
                if on_event:on_event(m)
                continue
            if 'error' in m:
                msg=m['error'].get('message','')
                if 'active writer' in msg.lower() or 'already locked' in msg.lower():raise Busy()
                raise RpcError(msg[:150])
            return m['result']

    def close(self):
        try:
            self.p.stdin.close()
            self.p.wait(timeout=6)
        except (OSError,subprocess.TimeoutExpired):
            if self.p.poll() is None:self.p.terminate()
    def __enter__(self):return self
    def __exit__(self,*args):self.close()

    def visible(self,tid):
        rows=self.call('thread/list',dict(includedThreadIds=[tid],currentAccountOnly=True,archived=False,
            limit=4,sourceKinds=['vscode','cli','appServer'],useStateDbOnly=True))['data']
        return any(row['id']==tid for row in rows)

    def compact(self,tid):
        if not self.visible(tid):raise RpcError("会话不可用，请确认账号和归档状态")
        row=catalog().get(tid)
        if not row or locked(tid):raise Busy()
        params=dict(threadId=tid,excludeTurns=True)
        if row.get("model"):params["model"]=row["model"]
        if row.get("effort"):params["config"]={"model_reasoning_effort":row["effort"]}
        r=self.call('thread/resume',params)
        if r['thread']['id']!=tid:raise RpcError("会话不匹配")
        if r['thread'].get("status",{}).get("type")=="active":raise Busy()
        done=False
        item=False
        def event(m):
            nonlocal item,done
            p=m.get('params',{})
            if p.get('threadId')!=tid:return
            method=m.get('method')
            if method=='thread/compacted' or (method=='item/completed' and p.get('item',{}).get('type')=='contextCompaction'):
                item=True
            if method=='turn/completed':
                turn=p['turn']
                if turn.get('status')!='completed':raise RpcError("压缩未完成，请检查登录、网络或额度")
                done=True
            if method=='error' and not p.get('willRetry'):raise RpcError("Codex 压缩失败，请检查网络和额度")
        if locked(tid):raise Busy()
        self.call('thread/compact/start',dict(threadId=tid),on_event=event)
        end=time.monotonic()+600
        while not done:event(self.next(end))
        if not item:raise RpcError("未收到压缩完成事件")

def read_db(name):
    return sqlite3.connect((HOME/name).as_uri()+'?mode=ro',uri=True,timeout=0.4)

def locked(tid):
    try:
        with (HOME/'thread-writer-locks'/(tid+'.lock')).open('rb') as fp:fp.read(1)
    except FileNotFoundError:return False
    except OSError:return True
    return False

def valid(t):
    return isinstance(t,str) and re.fullmatch(r"[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}",t)

def catalog():
    with contextlib.closing(read_db('state_5.sqlite')) as c:
        rows=c.execute("""select id,rollout_path,updated_at_ms,coalesce(nullif(name,''),title),model,reasoning_effort
         from threads where archived=0 and source in ('vscode','cli') and thread_source='user'
         and agent_role is null and attached_thread_parent_id is null and length(title)>0
         order by updated_at_ms desc limit 120""").fetchall()
    data={}
    for t,p,stamp,title,model,effort in rows:
        if not valid(t) or not p:continue
        path=Path(p.removeprefix('\\\\?\\'))
        if not path.is_absolute() or not path.resolve().is_relative_to(HOME/'sessions') or t not in path.name:continue
        data[t]=dict(path=path,time=(stamp or 0)/1000,title=' '.join(title.split())[:60],
            model=model or '',effort=effort or '')
    return data

def limit_for(window):
    try:
        cfg=tomllib.loads((HOME/'config.toml').read_text(encoding='utf-8-sig'))
        cap=int(cfg.get('model_auto_compact_token_limit') or 0)
        window=window or int(cfg.get('model_context_window',0)*.95)
    except (OSError,ValueError,TypeError):cap=0
    return min((n for n in (window,cap) if n>0),default=0)

def read_usage(path):
    # Read only tail records. Never expose prompts, tool results or headers to the UI.
    tokens=window=0
    compact=0
    running=None
    with path.open('rb') as fp:
        pos=fp.seek(0,2)
        carry=b''
        for index in range(12):
            if pos<=0:break
            n=min(262144,pos);pos-=n;fp.seek(pos)
            block=fp.read(n)+carry
            lines=block.split(b'\n')
            carry=lines.pop(0) if pos else b''
            if len(carry)>32768:carry=b' '
            for line in reversed(lines):
                if not (b'"token_count"' in line[:200] or b'"task_' in line[:200] or b'"turn_aborted"' in line[:200] or b'"compacted"' in line[:150]):continue
                # A compacted record may span many blocks. Only its header is needed.
                head=line.split(b'"payload"',1)[0][:150]
                if b'"compacted"' in head:
                    stamp=re.search(rb'"timestamp"\s*:\s*"([^"]+)"',head)
                    if stamp:
                        compact=datetime.datetime.fromisoformat(stamp[1].decode()).timestamp()
                        return tokens,window,compact,running
                try:a=json.loads(line)
                except ValueError:continue
                p=a.get('payload') or {}
                typ=p.get('type',a.get('type'))
                if typ=='token_count' and not tokens:
                    i=p.get('info') or {}
                    tokens=int((i.get('last_token_usage') or {}).get('total_tokens') or 0)
                    window=int(i.get('model_context_window') or 0)
                elif typ=='compacted':
                    compact=datetime.datetime.fromisoformat(a['timestamp']).timestamp()
                    return tokens,window,compact,running
                elif running is None and typ in ('task_complete','task_started','turn_aborted'):
                    running=typ=='task_started'
            if tokens and running is not None:break
    return tokens,window,compact,running

def emit(obj):
    print(json.dumps(obj,ensure_ascii=True),flush=True)

def friendly(e):
    if isinstance(e,RpcError) and re.match('[\u4e00-\u9fff]',str(e)):return str(e)
    if isinstance(e,sqlite3.Error):return "无法读取 Codex 用量，稍后重试"
    if isinstance(e,OSError):return "文件或服务暂不可用"
    return '未确认压缩完成，请检查 Codex'

class Monitor:
    """No job persistence or automatic submission. Commands only arrive over stdin."""
    def __init__(self):
        self.rows={}
        self.cache={}
        self.notes={}
        self.job=''
        self.messages=queue.Queue()
        self.nextload=0
        self.visible=set()
        self.lastsent=None

    def load(self):
        if not (HOME/'state_5.sqlite').is_file():
            raise RpcError("未发现本地数据，请先在 Codex 开始对话")
        now=time.monotonic()
        if now>=self.nextload:
            with Server() as server:
                listing=server.call('thread/list',dict(currentAccountOnly=True,
                    archived=False,limit=60,sourceKinds=['vscode','cli'],useStateDbOnly=True))
            self.visible={r['id'] for r in listing['data']}
            self.nextload=now+45
        self.rows={t:r for t,r in catalog().items() if t in self.visible}
        for t in self.cache.keys()-self.rows.keys():
            self.cache.pop(t,None)
            self.notes.pop(t,None)

    def state(self,t):
        path=self.rows[t]['path']
        try:
            st=path.stat()
            sig=(st.st_size,st.st_mtime_ns)
            if self.cache.get(t,(None,))[0]!=sig:
                self.cache[t]=(sig,read_usage(path))
            return self.cache[t][1]
        except (OSError,ValueError,TypeError):
            return 0,0,0,None

    def run_one(self,t):
        try:
            with Server() as server:
                if locked(t):raise Busy()
                server.compact(t)
            note="压缩完成，已收到 Codex 确认"
        except Busy:
            note="会话正在使用，请在原对话输入 /compact"
        except Exception as ex:
            note=friendly(ex)
        self.messages.put(('finished',t,note))

    def handle(self,cmd,t,arg):
        if cmd=='finished' and self.job==t:
            self.job=''
            self.notes[t]=arg
            self.cache.pop(t,None)
        elif cmd=='manual' and valid(t) and not self.job and t in self.rows:
            n,_,stamp,running=self.state(t)
            if locked(t) or running is True:
                self.notes[t]='请在原对话输入 /compact'
            elif not n or stamp>time.time()-20:
                self.notes[t]='暂无用量或刚刚压缩，请稍后刷新'
            else:
                self.job=t
                threading.Thread(target=self.run_one,args=(t,),daemon=True).start()
        self.lastsent=None

    def tick(self):
        self.load()
        items=[]
        limits={}
        for t in list(self.rows)[:30]:
            row=self.rows[t]
            n,w,_,running=self.state(t)
            if w not in limits:limits[w]=limit_for(w)
            cap=limits[w]
            busy=locked(t) or running is True
            stage='working' if t==self.job else 'copy' if busy else 'ready'
            if self.job:note='Codex 正在压缩，请稍候'
            elif not n:note='暂无用量，等待下一轮对话'
            elif busy:note='会话使用中，请在原对话发送 /compact'
            else:note='会话空闲，可手动压缩'
            if not self.job:note=self.notes.get(t,note)
            items.append(dict(id=t,title=row['title'],date=datetime.datetime.fromtimestamp(row['time']).strftime('%m/%d %H:%M'),
                 used=n,limit=cap,window=w,stage=stage,note=note))
        result=dict(items=items,count=int(bool(self.job)))
        if result!=self.lastsent:
            emit(result)
            self.lastsent=result

    def run(self):
        def get_input():
            for line in sys.stdin:
                try:obj=json.loads(line)
                except ValueError:continue
                if isinstance(obj,dict) and obj.get('cmd')=='manual' and valid(obj.get('id')):
                    self.messages.put(('manual',obj['id'],None))
            self.messages.put(('exit','',''))
        threading.Thread(target=get_input,daemon=True).start()
        while True:
            try:
                if self.messages.empty():self.tick()
                try:cmd,t,arg=self.messages.get(timeout=4)
                except queue.Empty:continue
                if cmd=='exit':
                    while self.job:self.handle(*self.messages.get())
                    return
                self.handle(cmd,t,arg)
            except (BrokenPipeError,EOFError):return
            except Exception as ex:
                self.lastsent=None
                self.rows={}
                emit(dict(error=friendly(ex)))
                time.sleep(6)

if __name__=='__main__' and sys.argv[1:]==['run']:
    Monitor().run()

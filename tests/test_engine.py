import sys, json, io, tempfile, time, unittest
from pathlib import Path
from contextlib import redirect_stdout
from unittest.mock import patch, MagicMock
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'src'))
import engine as e

T='10000000-1000-1000-1000-100000000000'

class Tests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.home=Path(tmp.name)
        self.file=self.home/'demo.jsonl'
        self.add('token_count',info=dict(last_token_usage=dict(total_tokens=145000),model_context_window=475000))
        (self.home/'config.toml').write_text('model_auto_compact_token_limit=150000')
        self.rows={T:dict(path=self.file,title='Test',time=time.time())}
        self.service=MagicMock()
        self.server=self.service.return_value.__enter__.return_value
        for key,value in [('HOME',self.home),('Server',self.service),('catalog',lambda:self.rows)]:
            p=patch.object(e,key,value)
            p.start()
            self.addCleanup(p.stop)
        self.m=e.Monitor()
        self.m.rows=self.rows
        self.m.load=lambda:None

    def add(self,kind,**kw):
        with self.file.open('a') as fp:
            fp.write(json.dumps(dict(type='event_msg',payload=dict(type=kind,**kw)))+'\n')

    def tick(self):
        with redirect_stdout(io.StringIO()):self.m.tick()
        return self.m.lastsent['items'][0]

    def test_usage_never_autosubmits(self):
        for _ in range(3):
            row=self.tick()
            self.assertEqual((row['limit'],row['used']),(150000,145000))
        self.service.assert_not_called()

    def test_active(self):
        self.add('task_started')
        self.assertEqual(self.tick()['stage'],'copy')
        self.m.handle('manual',T,None)
        self.assertEqual(self.m.job,'')

    def test_locked(self):
        with patch.object(e,'locked',return_value=True):
            self.assertEqual(self.tick()['stage'],'copy')
            self.m.handle('manual',T,None)
            self.assertEqual(self.m.job,'')

    def test_unknown(self):
        self.m.handle('manual',T[::-1],None)
        self.m.handle('manual','../',None)
        self.assertEqual(self.m.job,'')

    def test_single_submission(self):
        self.m.handle('manual',T,None)
        self.m.handle('manual',T,None)
        self.m.handle(*self.m.messages.get(timeout=3))
        self.server.compact.assert_called_once_with(T)
        self.assertIn('压缩完成',self.tick()['note'])

    def test_failure(self):
        self.server.compact.side_effect=e.RpcError('服务不可用')
        self.m.handle('manual',T,None)
        self.m.handle(*self.m.messages.get(timeout=3))
        self.assertIn('服务不可用',self.tick()['note'])
        self.tick()
        self.server.compact.assert_called_once_with(T)

    def test_no_data(self):
        self.file.write_text('bad record')
        self.m.handle('manual',T,None)
        self.assertEqual(self.m.job,'')

    def test_shorter_window(self):
        self.assertEqual(e.limit_for(100000),100000)

    def test_closed_account(self):
        server=MagicMock()
        server.visible.return_value=False
        with self.assertRaises(e.RpcError):RealServer.compact(server,T)
        server.call.assert_not_called()

    def test_missing_ack(self):
        server=MagicMock()
        server.call.return_value={'thread':{'id':T}}
        server.next.return_value={'method':'turn/completed','params':{'threadId':T,'turn':{'status':'completed'}}}
        with self.assertRaises(e.RpcError):RealServer.compact(server,T)

RealServer=e.Server
if __name__=='__main__':unittest.main()

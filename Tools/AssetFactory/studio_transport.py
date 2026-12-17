"""Use Codex's existing OAuth session. No credential access, automatic retries or URL logging."""
import json, os, queue, shutil, subprocess, threading, time

class Transport:
    def __init__(self, server='tripo', *, dispatch=False):
        self.server, self.dispatch = server, dispatch
        self.inbox = queue.Queue()
        self.serial = 0

    def __enter__(self):
        self.proc = subprocess.Popen([shutil.which('codex'),'app-server'],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
            text=True, encoding='utf-8')
        def read():
            try:
                for line in self.proc.stdout:
                    self.inbox.put(json.loads(line))
            finally:
                self.inbox.put(None)
        threading.Thread(target=read, daemon=True).start()
        try:
            self.rpc('initialize', clientInfo=dict(name='factory',version='1.1'),
                     capabilities=dict(experimentalApi=True))
            self.send(dict(method='initialized',params={}))
            self.tid=self.rpc('thread/start',ephemeral=True,cwd=os.getcwd())['thread']['id']
            rows=self.rpc('mcpServerStatus/list', threadId=self.tid,serverName=self.server)['data']
            row=next(r for r in rows if r['name']==self.server)
            self.tools=row['tools']
            self.auth=row['authStatus']
            return self
        except BaseException:
            self.__exit__()
            raise

    def send(self,msg):
        print(json.dumps(msg),file=self.proc.stdin,flush=True)

    def rpc(self,method,**params):
        self.serial+=1
        self.send(dict(method=method,id=self.serial,params=params))
        end=time.monotonic()+90
        while True:
            try:
                result=self.inbox.get(timeout=max(0,end-time.monotonic()))
            except queue.Empty:
                raise TimeoutError('Unknown state. Reconcile before any action.') from None
            if result is None:
                raise ConnectionError('Codex disconnected')
            if result.get('id')==self.serial and 'method' not in result:
                if 'error' in result:
                    raise RuntimeError('Unconfirmed MCP call')
                return result['result']

    def __call__(self,name,params):
        allowed = self.server=='tripo' and (name.startswith(('tripo_get_', 'tripo_list_')) or
            self.dispatch and name in {'tripo_create_image_upload_grant','tripo_image_to_model','tripo_export_model'})
        if not (allowed or (self.server,name)==('redweirPilot','map_status')):
            raise PermissionError(name)
        r=self.rpc('mcpServer/tool/call',threadId=self.tid,server=self.server,tool=name,arguments=params)
        if r.get('isError'):
            raise RuntimeError('Unconfirmed provider result')
        return r.get('structuredContent') or json.loads(r['content'][0]['text'])

    def __exit__(self,*args):
        self.proc.terminate()
        try:
            self.proc.wait(timeout=5)
        except subprocess.TimeoutExpired:
            self.proc.kill()
            self.proc.wait()

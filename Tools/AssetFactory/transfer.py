import sys,pathlib,json,asyncio,uuid
sys.path.insert(0,str(pathlib.Path.home()/'AppData/Roaming/Blender Foundation/Blender/5.3/scripts/addons/Tripo3d_Blender_Bridge/lib'))
import websockets
async def send(port,file):
    target={60600:"Blender",60610:"Unity"}[port]
    data=file.read_bytes()
    kind=file.suffix.lower()[1:]
    if kind not in (['fbx','glb'] if port==60600 else ['fbx']) or not 0<len(data)<=67108864: raise ValueError("Unsupported model or >64MiB")
    uid=str(uuid.uuid4())
    async with websockets.connect(f"ws://127.0.0.1:{port}/",compression=None,ping_interval=None,close_timeout=2) as ws:
        if port==60600: await ws.send(json.dumps(dict(type="handshake",payload=dict(clientName="Local QA",protocolVersion="1.0.0"))))
        ack=json.loads(await asyncio.wait_for(ws.recv(),8))
        print(ack,flush=True)
        if ack['type']!='handshake_ack' or ack['payload']['clientName']!=target or not ack['payload']['success']: raise ValueError("Unexpected bridge")
        size=4*1024*1024
        for i,start in enumerate(range(0,len(data),size)):
            chunk=data[start:start+size]
            meta=dict(type='file_transfer',payload=dict(fileId=uid,fileName=file.name,fileType=kind,chunkIndex=i,chunkTotal=(len(data)+size-1)//size,chunkSize=len(chunk)))
            await ws.send(json.dumps(meta).encode()+chunk)
            response=json.loads(await asyncio.wait_for(ws.recv(),30))
            if response['type']!='file_transfer_ack' or not response['payload']['success'] or response['payload']['fileId']!=uid: raise RuntimeError(response)
        while True:
            raw=await asyncio.wait_for(ws.recv(),60)
            print(repr(raw)[:350],flush=True)
            if not raw: continue
            msg=json.loads(raw)
            if msg['type']=='import_complete' and msg['payload']['fileId']==uid:
                if not msg['payload']['success']: raise RuntimeError(msg)
                return
asyncio.run(send(int(sys.argv[1]),pathlib.Path(sys.argv[2])))
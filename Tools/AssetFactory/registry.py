"""Offline registry and review queue. No network submission or billing."""
import argparse, hashlib, json, sqlite3, shutil
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
from PIL import Image
from collections import Counter

def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()

def classify(path, rules):
    if not path.name.startswith(rules['prefix']) or path.suffix.lower()!='.png': return
    for pattern,batch in rules['batches'].items():
        if path.match(pattern): return batch

def scan(p):
    sha=digest(p)
    with Image.open(p) as im:
        im.load()
        gray=im.convert('L').resize((9,8))
        d=sum(int(gray.getpixel((x,y))>gray.getpixel((x+1,y)))<<(8*y+x) for y in range(8) for x in range(8))
        return sha,d,im.size

def build(root, out, models):
    if out.resolve()!=Path('D:/EternalAssetFactory/Redweir').resolve(): raise ValueError('Use persistent source cache')
    rules=json.loads((root/'factory.json' if (root/'factory.json').exists() else Path(__file__).with_name('Redweir.json')).read_text())
    selected=sorted((classify(p,rules),p) for p in root.glob('*/*.png') if classify(p,rules))
    counts=Counter(i for i,p in selected)
    if [counts[i] for i in range(1,len(rules['counts'])+1)]!=rules['counts']: raise ValueError(counts)
    db=sqlite3.connect(Path('D:/EternalAssetFactory/Redweir/registry.sqlite').as_uri()+'?mode=rw',uri=True)
    if db.execute('pragma integrity_check').fetchall()!=[('ok',)] or not db.execute('select count(*) from deployments').fetchone()[0]:
        raise ValueError("Stop and reconcile with Studio")
    db.executescript("""
    CREATE TABLE IF NOT EXISTS assets(id TEXT PRIMARY KEY,batch INTEGER,source TEXT,sha TEXT,dhash TEXT,width INTEGER,height INTEGER,review TEXT,job TEXT,locked INTEGER DEFAULT 1);
    CREATE TABLE IF NOT EXISTS jobs(key TEXT PRIMARY KEY,state TEXT DEFAULT 'HOLD',task TEXT UNIQUE,generation INTEGER,texture INTEGER,export INTEGER,spent INTEGER,model TEXT,settings TEXT);
    CREATE TABLE IF NOT EXISTS attempts(key TEXT,task TEXT UNIQUE,state TEXT,spent INTEGER);
    """)
    seen={}
    files=sorted(models.rglob('*.fbx')) if models else []
    with ThreadPoolExecutor(max_workers=5) as pool, db:
        for (batch,p),(sha,d,size) in zip(selected,pool.map(scan,[p for i,p in selected])):
            name=p.stem
            settings=dict(mode='image_to_model',quality='high',texture=True,pbr='if supported',texture_target=2048,format='glb',rig=False,animation=False)
            config=json.dumps(settings,sort_keys=True)
            key=hashlib.sha256((sha+config).encode()).hexdigest()
            dest=out/'sources'/sha/p.name
            dest.parent.mkdir(exist_ok=True,parents=True)
            if not dest.exists(): shutil.copyfile(p,dest)
            if digest(dest)!=sha: raise ValueError(name)
            review=[]
            for other,(h,ph) in seen.items():
                if sha==h: review.append('identical:'+other)
                elif (d^ph).bit_count()<=6: review.append('similar:'+other)
            seen[name]=(sha,d)
            for token,match in rules.get('reuse',{}).items():
                if token in name:
                    hits=[f for f in files if match in f.stem]
                    if hits: review.append('review model:'+str(hits[-1]))
            if name in rules.get('neverGenerate',[]): review.append('REUSE ONLY')
            if name==rules.get('pilot'): review.append('PILOT QUOTE REQUIRED')
            prior=db.execute('select job from assets where id=?',(name,)).fetchone()
            if prior and prior[0]!=key: raise ValueError('Review changed source before replacing '+name)
            db.execute("INSERT OR IGNORE INTO jobs(key,settings) VALUES(?,?)",(key,config))
            db.execute("""INSERT INTO assets(id,batch,source,sha,dhash,width,height,review,job) VALUES(?,?,?,?,?,?,?,?,?)
            ON CONFLICT(id) DO UPDATE SET batch=excluded.batch,source=excluded.source,sha=excluded.sha,dhash=excluded.dhash,width=excluded.width,height=excluded.height,review=excluded.review,job=excluded.job""",
            (name,batch,str(p.relative_to(root)),sha,format(d,'016x'),*size,' | '.join(review),key))
        if db.execute('select count(*) from assets').fetchone()[0]!=sum(rules['counts']): raise ValueError('Unexpected registry drift')
    print(counts,len(set(h for h,d in seen.values())))
    print(db.execute("select id,review from assets where review!=''").fetchall())
    db.close()
if __name__=='__main__':
    a=argparse.ArgumentParser()
    for k in ('root','out','models'): a.add_argument(k,type=Path)
    args=a.parse_args()
    args.out.mkdir(exist_ok=True,parents=True)
    build(args.root,args.out,args.models)

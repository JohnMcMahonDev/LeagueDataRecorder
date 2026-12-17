"""Usage: python prepare.py spellmapper_balanced_test.py Models
Requires original trusted balanced script and its sibling Models directory.
"""
import runpy,sys,json,math,struct
from pathlib import Path
s=runpy.run_path(sys.argv[1])
out=Path(sys.argv[2])
out.mkdir(exist_ok=True,parents=True)
(out/'rules.json').write_text(json.dumps({k:sorted(s[k]) for k in ['COMMON_TERMS','FUNCTION_WORDS','COMMON_ENGLISH','ORDINARY_GRAMMAR','STATUS_WORDS','ACTIVITY_WORDS','TACTICAL_VERBS']}),encoding='utf8')
pool=s['load_dummy_pool'](s['MODELS']/'big_sample.txt')
print(len(pool),flush=True)
(out/'pool.txt').write_bytes(('\n'.join(pool)+'\n').encode())
del pool
banned=set()
groups={}
for line in open(s['MODELS']/'replacement_vocab_filt.txt',encoding='utf8'):
    orig,rep,joint,total,freq=line.strip().split('\t')
    rep=rep.replace('<DELETE>','=')
    if not rep.replace('=','').strip():continue
    if int(freq)>125000: banned.add(rep)
    key=orig.replace(' ','')
    groups.setdefault(key,[]).append((rep,int(joint),int(total)))
(out/'banned.txt').write_bytes(('\n'.join(sorted(banned))+'\n').encode())
with (out/'mappings.bin').open('wb') as f:
    f.write(b'NG01')
    for key,rows in groups.items():
        data=bytearray()
        for rep,joint,total in rows:
            raw=rep.encode()
            data+=struct.pack('<iiB',joint,total,len(raw))+raw
        key=key.encode()
        f.write(struct.pack('<B',len(key))+key+struct.pack('<i',len(data))+data)
print(len(groups))

"""Rebuild the supplied six-layer SpellMapper inference graph with shared weights.
Usage: python export.py training_10m_5ep.nemo Models   (requires numpy and onnx)
"""
import collections, io, pickle, sys, tarfile, zipfile
from pathlib import Path
import numpy as np
import onnx
from onnx import helper as h, numpy_helper as nh, TensorProto as T

out=Path(sys.argv[2])
out.mkdir(exist_ok=True,parents=True)
with tarfile.open(sys.argv[1]) as archive:
    def member(suffix):
        return archive.extractfile(next(m for m in archive if m.name.endswith(suffix))).read()
    (out/'vocab.txt').write_bytes(member('_vocab.txt'))
    z=zipfile.ZipFile(io.BytesIO(member('model_weights.ckpt')))
root=z.namelist()[0].split('/')[0]+'/'
def tensor(storage,offset,size,strides,*_):
    arr=np.frombuffer(z.read(root+'data/'+storage[2]),dtype=storage[1],offset=offset*4)
    arr=arr.reshape(size)
    assert tuple(i//arr.itemsize for i in arr.strides)==strides
    return arr
class Weights(pickle.Unpickler):
    def find_class(self,module,name):
        return {('collections','OrderedDict'):collections.OrderedDict,
                ('torch','LongStorage'):'<i8',('torch','FloatStorage'):'<f4',
                ('torch._utils','_rebuild_tensor_v2'):tensor}[module,name]
    def persistent_load(self,key):
        return key
w=Weights(io.BytesIO(z.read(root+'data.pkl'))).load()
assert w['logits.mlp.layer0.weight'].shape==(11,1536)
nodes=[]; init={}; inputs=[]
def const(name,array):
    if name not in init: init[name]=nh.from_array(np.asarray(array),name)
    return name
def weight(k,transpose=False):
    return const(k,w[k].T if transpose else w[k])
def op(t,*args,**attrs):
    name='v'+str(len(nodes))
    nodes.append(h.make_node(t,list(args),[name],name=name,**attrs))
    return name
def linear(x,k):
    return op('Add',op('MatMul',x,weight(k+'.weight',True)),weight(k+'.bias'))
def norm(x,k):
    return op('LayerNormalization',x,weight(k+'.weight'),weight(k+'.bias'),epsilon=1e-12)
def inp(k,s):
    inputs.append(h.make_tensor_value_info(k,T.INT64,['batch',s]))
    return k
def f(v): return const('f'+str(v),np.float32(v))
def encoder(suffix,s):
    ids,mask,segments=[inp(k+suffix,s) for k in ('input_ids','input_mask','segment_ids')]
    lens=op('Shape',ids,start=1,end=2)
    pos=op('Slice',const('positions',np.arange(512)),const('zero',[0]),lens)
    def emb(k,idx): return op('Gather',weight('bert_model.embeddings.'+k+'_embeddings.weight'),idx)
    x=op('Add',emb('word',ids),emb('token_type',segments))
    x=norm(op('Add',x,emb('position',pos)),'bert_model.embeddings.LayerNorm')
    bias=op('Mul',op('Sub',f(1),op('Cast',op('Unsqueeze',mask,const('axes',[1,2])),to=T.FLOAT)),f(-10000))
    for i in range(6):
        k=f'bert_model.encoder.layer.{i}.'
        def proj(name,perm):
            y=linear(x,k+'attention.self.'+name)
            return op('Transpose',op('Reshape',y,const('heads',[0,0,12,64])),perm=perm)
        q=proj('query',[0,2,1,3])
        key=proj('key',[0,2,3,1])
        value=proj('value',[0,2,1,3])
        att=op('Softmax',op('Add',op('Div',op('MatMul',q,key),f(8)),bias),axis=-1)
        y=op('Transpose',op('MatMul',att,value),perm=[0,2,1,3])
        y=linear(op('Reshape',y,const('hidden',[0,0,768])),k+'attention.output.dense')
        x=norm(op('Add',y,x),k+'attention.output.LayerNorm')
        a=linear(x,k+'intermediate.dense')
        gelu=op('Mul',op('Mul',a,f(.5)),op('Add',op('Erf',op('Div',a,f(2**.5))),f(1)))
        x=norm(op('Add',linear(gelu,k+'output.dense'),x),k+'output.LayerNorm')
    return x
chars=encoder('','characters')
pieces=encoder('_for_subwords','pieces')
idx=inp('character_pos_to_subword_pos','characters')
aligned=op('GatherND',pieces,op('Unsqueeze',idx,const('last',[-1])),batch_dims=1)
linear(op('Concat',chars,aligned,axis=2),'logits.mlp.layer0')
nodes[-1].output[0]='logits'
graph=h.make_graph(nodes,'SpellMapper',inputs,[h.make_tensor_value_info('logits',T.FLOAT,['batch','characters',11])],list(init.values()))
m=h.make_model(graph,producer_name='League Recorder',ir_version=9,opset_imports=[h.make_opsetid('',17)])
onnx.checker.check_model(m,full_check=True)
onnx.save(m,out/'SpellMapper.onnx')

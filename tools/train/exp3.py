import torch,copy,onnx,os
from onnx import helper,numpy_helper,TensorProto
from transformers import AutoModelForMaskedLM
from onnxruntime.quantization import quantize_dynamic,QuantType
m=AutoModelForMaskedLM.from_pretrained('m/ft2-mix',attn_implementation='eager').eval();K=8
class T(torch.nn.Module):
    def __init__(s):
        super().__init__();s.top=copy.deepcopy(m.bert.encoder.layer[K:]);s.head=torch.nn.Linear(768,4);d=torch.load('m/tag.pt');s.top.load_state_dict(d['top']);s.head.load_state_dict(d['head'])
    def forward(s,h,att):
        a=(1.-att[:,None,None,:].float())*-1e4
        for l in s.top: h=l(h,a);h=h[0] if isinstance(h,tuple) else h
        return s.head(h).softmax(-1)
h=torch.randn(2,20,768)
torch.onnx.export(T().eval(),(h,torch.ones(2,20,dtype=torch.long)),'tag32.onnx',input_names=['h','att'],output_names=['tag'],dynamic_axes={'h':{0:'b',1:'n'},'att':{0:'b',1:'n'}},opset_version=17,dynamo=False)
quantize_dynamic('tag32.onnx','tag8.onnx',weight_type=QuantType.QInt8,per_channel=True,reduce_range=False)
a=onnx.load('../../model/zh-model.onnx');b=onnx.load('tag8.onnx');H='/b/encoder/layer.7/output/LayerNorm/LayerNormalization_output_0'
ren=lambda x:H if x=='h' else x if x in('att','tag','') else 'T/'+x
for i in b.graph.initializer: i.name='T/'+i.name
for n in b.graph.node:
    n.name='T/'+n.name;n.input[:]=[ren(x) for x in n.input];n.output[:]=[ren(x) for x in n.output]
a.graph.node.extend(b.graph.node);a.graph.initializer.extend(b.graph.initializer);a.graph.output.extend(b.graph.output)
have={(o.domain,o.version) for o in a.opset_import}
for o in b.opset_import:
    if (o.domain,o.version) not in have: a.opset_import.append(o)
onnx.checker.check_model(a);onnx.save(a,'zh-model-08.onnx');print(os.path.getsize('zh-model-08.onnx'),os.path.getsize('tag8.onnx'))
import onnxruntime as ort,numpy as np
A=ort.InferenceSession('../../model/zh-model.onnx');B=ort.InferenceSession('zh-model-08.onnx')
rng=np.random.default_rng(0)
for _ in range(20):
    x=rng.integers(5,9000,(2,30));f=dict(ids=x,att=np.ones_like(x),sel=np.array([3,40]))
    assert (A.run(['lp'],f)[0]==B.run(['lp','tag'],f)[0]).all()
print('原有輸出逐位元相同')

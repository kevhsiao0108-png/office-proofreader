import torch,onnx,os,json,collections
from transformers import AutoModelForMaskedLM
from onnxruntime.quantization import quantize_dynamic,QuantType
from common import conf,cjk
import sys; N=sys.argv[1]; O=sys.argv[2]; m=AutoModelForMaskedLM.from_pretrained(N,attn_implementation='eager').eval()
V=[w.rstrip('\n') for w in open('m/bert-base-chinese/vocab.txt',encoding='utf8')]
# 只留單字、標點、英數單元；去掉沒用到的 ## 字
keep=[i for i,w in enumerate(V) if i in(0,100,101,102,103) or not w.startswith(('##','[unused'))]
W=m.bert.embeddings.word_embeddings.weight.data[keep].clone(); b=m.cls.predictions.bias.data[keep].clone()
print('詞彙',len(V),'→',len(keep)); open('vocab_small.txt','w',encoding='utf8').write('\n'.join(V[i] for i in keep)+'\n')
m.bert.embeddings.word_embeddings=torch.nn.Embedding(len(keep),768,_weight=W); m.bert.embeddings.word_embeddings.padding_idx=0
class M(torch.nn.Module):
    def __init__(s): super().__init__(); s.b=m.bert; s.t=m.cls.predictions.transform; s.w=torch.nn.Parameter(W.t().contiguous().clone()); s.c=torch.nn.Parameter(b)
    def forward(s,ids,att,sel):
        h=s.b(input_ids=ids,attention_mask=att).last_hidden_state.reshape(-1,768)
        return (torch.matmul(s.t(h[sel]),s.w)+s.c).log_softmax(-1)
ids=torch.randint(200,900,(2,20))
torch.onnx.export(M().eval(),(ids,torch.ones_like(ids),torch.tensor([3,25,7])),O+'32.onnx',input_names=['ids','att','sel'],output_names=['lp'],dynamic_axes={'ids':{0:'b',1:'n'},'att':{0:'b',1:'n'},'sel':{0:'k'}},opset_version=17,dynamo=False)
quantize_dynamic(O+'32.onnx',O+'8.onnx',weight_type=QuantType.QInt8,per_channel=True,reduce_range=False)
for f in(O+'32.onnx',O+'8.onnx'): print(f,os.path.getsize(f)//10**6,'MB')

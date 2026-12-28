import torch
from transformers import AutoModelForMaskedLM as A
a=A.from_pretrained('m/bert-base-chinese');b=A.from_pretrained('m/ft2').state_dict();s=a.state_dict()
a.load_state_dict({k:(v+b[k])/2 if v.is_floating_point() else v for k,v in s.items()}); a.save_pretrained('m/ft2-mix')

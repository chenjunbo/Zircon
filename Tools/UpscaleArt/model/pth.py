# Safe reader for a PyTorch .pth state dict: never runs pickled code; only rebuilds float tensors.
import pickle, zipfile, struct, sys
class D(dict): pass
class Storage:
    def __init__(s, key, dtype): s.key, s.dtype = key, dtype
class T:
    def __init__(s, st, off, size, stride): s.st, s.off, s.size, s.stride = st, off, tuple(size), tuple(stride)
def rebuild(st, off, size, stride, *a): return T(st, off, size, stride)
class U(pickle.Unpickler):
    def find_class(s, mod, name):
        if (mod, name) == ('torch._utils', '_rebuild_tensor_v2'): return rebuild
        if (mod, name) == ('collections', 'OrderedDict'): return D
        if mod == 'torch' and name == 'FloatStorage': return 'float'
        raise pickle.UnpicklingError(f'refused {mod}.{name}')
    def persistent_load(s, pid):
        _, dtype, key, loc, n = pid
        if dtype != 'float': raise pickle.UnpicklingError('only float storages')
        return Storage(key, dtype)
def load(path):
    z = zipfile.ZipFile(path); names = z.namelist(); root = names[0].split('/')[0]
    obj = U(__import__('io').BytesIO(z.read(root + '/data.pkl'))).load()
    if 'params' in obj: obj = obj['params']
    out = {}
    for k, t in obj.items():
        raw = z.read(f'{root}/data/{t.st.key}')
        n = 1
        for d in t.size: n *= d
        # contiguous check
        exp, acc = [], 1
        for d in reversed(t.size): exp.insert(0, acc); acc *= d
        assert tuple(exp) == t.stride or n == 1, (k, t.stride)
        out[k] = (t.size, list(struct.unpack_from('<%df' % n, raw, t.off * 4)))
    return out
if __name__ == '__main__':
    for k, (s, v) in load(sys.argv[1]).items(): print(k, s)

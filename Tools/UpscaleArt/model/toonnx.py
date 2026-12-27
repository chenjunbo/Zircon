# Writes an ONNX model of Real-ESRGAN's SRVGGNetCompact from a .pth (read by pth.py, no torch). Hand-rolled protobuf.
import struct, sys
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from pth import load
def vint(n):
    n &= (1 << 64) - 1; b = bytearray()
    while True:
        c = n & 0x7F; n >>= 7
        if n: b.append(c | 0x80)
        else: b.append(c); return bytes(b)
def key(f, wt): return vint((f << 3) | wt)
def fi(f, n): return key(f, 0) + vint(n)
def fb(f, data):
    if isinstance(data, str): data = data.encode()
    return key(f, 2) + vint(len(data)) + data
def ff(f, x): return key(f, 5) + struct.pack('<f', x)
def tensor(name, dims, vals, dtype=1):
    raw = struct.pack('<%df' % len(vals), *vals) if dtype == 1 else struct.pack('<%de' % len(vals), *vals) if dtype == 10 else struct.pack('<%dq' % len(vals), *vals)
    return b''.join(fi(1, d) for d in dims) + fi(2, dtype) + fb(8, name) + fb(9, raw)
def attr_i(n, v): return fb(1, n) + fi(20, 2) + fi(3, v)
def attr_s(n, v): return fb(1, n) + fi(20, 3) + fb(4, v)
def attr_ints(n, vs): return fb(1, n) + fi(20, 7) + b''.join(fi(8, v) for v in vs)
def node(op, ins, outs, name, attrs=()):
    return b''.join(fb(1, i) for i in ins) + b''.join(fb(2, o) for o in outs) + fb(3, name) + fb(4, op) + b''.join(fb(5, a) for a in attrs)
def vinfo(name, dims):
    dimp = b''.join(fb(1, fi(1, d) if isinstance(d, int) else fb(2, d)) for d in dims)
    return fb(1, name) + fb(2, fb(1, fi(1, 1) + fb(2, dimp)))
def build(pth, out, half=False):
    w = load(pth); idx = sorted({int(k.split('.')[1]) for k in w})
    dt = 10 if half else 1
    nodes, inits, cur = [], [], 'x'
    if half:
        nodes.append(node('Cast', ['x'], ['xh'], 'tohalf', [attr_i('to', 10)])); cur = 'xh'
    src = cur
    for i in idx:
        wk, bk = f'body.{i}.weight', f'body.{i}.bias'
        s, v = w[wk]
        if len(s) == 4:
            inits += [tensor(wk, s, v, dt), tensor(bk, *w[bk], dt)]
            o = f'c{i}'; nodes.append(node('Conv', [cur, wk, bk], [o], f'conv{i}', [attr_ints('kernel_shape', [3, 3]), attr_ints('pads', [1, 1, 1, 1])])); cur = o
        else:
            inits.append(tensor(wk, [s[0], 1, 1], v, dt))
            o = f'p{i}'; nodes.append(node('PRelu', [cur, wk], [o], f'prelu{i}')); cur = o
    outc = w[f'body.{idx[-1]}.weight'][0][0]; up = int(round((outc / 3) ** 0.5))
    nodes.append(node('DepthToSpace', [cur], ['ps'], 'pixelshuffle', [attr_i('blocksize', up), attr_s('mode', 'CRD')]))
    inits.append(tensor('scales', [4], [1.0, 1.0, float(up), float(up)]))
    nodes.append(node('Resize', [src, '', 'scales'], ['base'], 'nearest', [attr_s('mode', 'nearest'), attr_s('coordinate_transformation_mode', 'asymmetric'), attr_s('nearest_mode', 'floor')]))
    nodes.append(node('Add', ['ps', 'base'], ['yh' if half else 'y'], 'add'))
    if half: nodes.append(node('Cast', ['yh'], ['y'], 'tofloat', [attr_i('to', 1)]))
    graph = b''.join(fb(1, n) for n in nodes) + fb(2, 'srvgg') + b''.join(fb(5, t) for t in inits) + fb(11, vinfo('x', [1, 3, 'h', 'w'])) + fb(12, vinfo('y', [1, 3, 'H', 'W']))
    model = fi(1, 7) + fb(2, 'zircon-toonnx') + fb(7, graph) + fb(8, fb(1, '') + fi(2, 13))
    open(out, 'wb').write(model); print(out, len(model), 'bytes, convs', sum(1 for i in idx if len(w[f'body.{i}.weight'][0]) == 4), 'scale', up)
if __name__ == '__main__': build(sys.argv[1], sys.argv[2], '--fp16' in sys.argv)

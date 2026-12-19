"""Lower the supported WindFX SPIR-V profiles to LLVM AMDGPU IR."""
import itertools
import math
import struct


# SPIR-V core opcodes. No dependency on a host SPIR-V toolchain.
OPS = {
    3: 'Source', 5: 'Name', 6: 'MemberName', 11: 'ExtInstImport', 12: 'ExtInst',
    14: 'MemoryModel', 15: 'EntryPoint', 16: 'ExecutionMode', 17: 'Capability',
    19: 'TypeVoid', 20: 'TypeBool', 21: 'TypeInt', 22: 'TypeFloat', 23: 'TypeVector',
    25: 'TypeImage', 27: 'TypeSampledImage', 29: 'TypeRuntimeArray', 30: 'TypeStruct', 32: 'TypePointer',
    33: 'TypeFunction', 41: 'ConstantTrue', 42: 'ConstantFalse', 43: 'Constant',
    44: 'ConstantComposite', 54: 'Function', 56: 'FunctionEnd', 59: 'Variable',
    61: 'Load', 62: 'Store', 65: 'AccessChain', 71: 'Decorate', 72: 'MemberDecorate',
    79: 'VectorShuffle', 80: 'CompositeConstruct', 81: 'CompositeExtract', 82: 'CompositeInsert',
    87: 'ImageSampleImplicitLod', 88: 'ImageSampleExplicitLod', 99: 'ImageWrite',
    109: 'ConvertFToU', 110: 'ConvertFToS', 111: 'ConvertSToF', 112: 'ConvertUToF',
    127: 'FNegate', 128: 'IAdd', 129: 'FAdd', 130: 'ISub', 131: 'FSub', 132: 'IMul',
    133: 'FMul', 136: 'FDiv', 142: 'VectorTimesScalar',
    148: 'Dot', 154: 'Any', 155: 'All', 168: 'LogicalNot', 169: 'Select',
    170: 'IEqual', 171: 'INotEqual', 172: 'UGreaterThan', 173: 'SGreaterThan',
    174: 'UGreaterThanEqual', 175: 'SGreaterThanEqual', 176: 'ULessThan', 177: 'SLessThan',
    178: 'ULessThanEqual', 179: 'SLessThanEqual', 180: 'FOrdEqual', 182: 'FOrdNotEqual',
    184: 'FOrdLessThan', 186: 'FOrdGreaterThan', 188: 'FOrdLessThanEqual',
    190: 'FOrdGreaterThanEqual', 194: 'ShiftRightLogical', 195: 'ShiftRightArithmetic',
    196: 'ShiftLeftLogical', 197: 'BitwiseOr', 198: 'BitwiseXor', 199: 'BitwiseAnd',
    245: 'Phi', 246: 'LoopMerge', 247: 'SelectionMerge',
    248: 'Label', 249: 'Branch', 250: 'BranchConditional', 251: 'Switch', 253: 'Return',
}
ALU = {'FAdd': 'fadd', 'FSub': 'fsub', 'FMul': 'fmul',
       'FOrdEqual': 'fcmp oeq', 'FOrdNotEqual': 'fcmp one',
       'FOrdLessThan': 'fcmp olt', 'FOrdGreaterThan': 'fcmp ogt',
       'FOrdLessThanEqual': 'fcmp ole', 'FOrdGreaterThanEqual': 'fcmp oge'}
INT_ALU = {'IAdd': 'add', 'ISub': 'sub', 'IMul': 'mul', 'IEqual': 'icmp eq', 'INotEqual': 'icmp ne',
           'UGreaterThan': 'icmp ugt', 'SGreaterThan': 'icmp sgt', 'UGreaterThanEqual': 'icmp uge',
           'SGreaterThanEqual': 'icmp sge', 'ULessThan': 'icmp ult', 'SLessThan': 'icmp slt',
           'ULessThanEqual': 'icmp ule', 'SLessThanEqual': 'icmp sle', 'ShiftRightLogical': 'lshr',
           'ShiftRightArithmetic': 'ashr', 'ShiftLeftLogical': 'shl', 'BitwiseOr': 'or',
           'BitwiseXor': 'xor', 'BitwiseAnd': 'and'}
CONVERT = {'ConvertFToU': 'fptoui float', 'ConvertFToS': 'fptosi float',
           'ConvertSToF': 'sitofp i32', 'ConvertUToF': 'uitofp i32'}
START = """target triple = "amdgcn-amd-amdpal"

declare float @llvm.amdgcn.interp.p1(float, i32 immarg, i32 immarg, i32)
declare float @llvm.amdgcn.interp.p2(float, float, i32 immarg, i32 immarg, i32)
declare <4 x float> @llvm.amdgcn.image.sample.2d.v4f32.f32(i32 immarg, float, float, <8 x i32>, <4 x i32>, i1 immarg, i32 immarg, i32 immarg)
declare <4 x float> @llvm.amdgcn.image.sample.l.2d.v4f32.f32(i32 immarg, float, float, float, <8 x i32>, <4 x i32>, i1 immarg, i32 immarg, i32 immarg)
declare <4 x float> @llvm.amdgcn.s.buffer.load.v4f32(<4 x i32>, i32, i32 immarg)
declare <2 x half> @llvm.amdgcn.cvt.pkrtz(float, float)
declare void @llvm.amdgcn.exp.compr.v2f16(i32 immarg, i32 immarg, <2 x half>, <2 x half>, i1 immarg, i1 immarg)
declare float @llvm.floor.f32(float)
declare float @llvm.maxnum.f32(float, float)
declare float @llvm.minnum.f32(float, float)
declare float @llvm.amdgcn.rcp.f32(float)
declare float @llvm.fabs.f32(float)
declare float @llvm.ceil.f32(float)
declare float @llvm.trunc.f32(float)
declare float @llvm.sqrt.f32(float)
declare float @llvm.exp2.f32(float)
declare float @llvm.log2.f32(float)
declare float @llvm.amdgcn.sin.f32(float)
declare float @llvm.amdgcn.cos.f32(float)
declare i32 @llvm.amdgcn.raw.buffer.load.i32(<4 x i32>, i32, i32, i32 immarg)
declare void @llvm.amdgcn.raw.buffer.store.i32(i32, <4 x i32>, i32, i32, i32 immarg)
declare void @llvm.amdgcn.image.store.2d.v4f32.i32(<4 x float>, i32 immarg, i32, i32, <8 x i32>, i32 immarg, i32 immarg)
"""
# Keep the primitive mask in s16 in both profiles. The last four user SGPRs
# hold either the constant buffer V# or the extended resource table pointer.
PS = ('define amdgpu_ps void @main(<8 x i32> inreg %texture, <4 x i32> inreg %sampler, '
      '{user}, i32 inreg %mask, float %i, float %j) #0 {{')
END = """}

attributes #0 = { "amdgpu-ps-input-addr"="2" "amdgpu-ps-input-enable"="2" "no-signed-zeros-fp-math"="true" }"""


def require(condition, message):
    if not condition:
        raise ValueError(message)


def word_float(n):
    f, = struct.unpack('<f', struct.pack('<I', n))
    require(math.isfinite(f), 'Non-finite constant')
    return '0x' + struct.pack('>d', f).hex().upper()


def instructions(data):
    require(len(data) % 4 == 0 and 20 < len(data) < 1048576, 'Invalid SPIR-V size')
    words = struct.unpack(f'<{len(data) // 4}I', data)
    require(words[0] == 0x07230203 and words[4] == 0, 'Expected SPIR-V')
    pos = 5
    while pos < len(words):
        count, op = divmod(words[pos], 65536)
        require(count > 0 and pos + count <= len(words), 'Malformed SPIR-V instruction')
        require(op in OPS, f'Unsupported SPIR-V opcode {op}')
        yield OPS[op], words[pos + 1: pos + count]
        pos += count


def module(data, stage, compute=None):
    """Read declarations and enforce the selected graphics or compute ABI."""
    types, values, attrs, offsets, resources = {}, {}, {}, {}, {}
    funcs, glsl, entry, uniform_bytes = [], None, None, 0
    for op, a in instructions(data):
        if op in ('Source', 'Name', 'MemberName', 'TypeVoid', 'TypeFunction'):
            continue
        if op == 'EntryPoint':
            require(not entry and a[0] == stage, 'Expected a single matching entry point')
            entry = a[1]
        elif op == 'Capability':
            require(a == (1,), 'Only Shader capability is supported')
        elif op == 'MemoryModel':
            require(a == (0, 1), 'Expected Logical GLSL450')
        elif op == 'ExecutionMode' and compute:
            require(a[:2] == (entry, 17) and compute.local_size is None, 'Expected one compute LocalSize')
            compute.local_size = a[2:]
        elif op == 'ExecutionMode':
            require(a == (entry, 7), 'Expected OriginUpperLeft')
        elif op == 'ExtInstImport':
            text = struct.pack(f'<{len(a)-1}I', *a[1:]).rstrip(b'\0')
            require(text == b'GLSL.std.450', 'Unsupported SPIR-V extension')
            glsl = a[0]
        elif op == 'Decorate':
            allowed = (2, 3, 6, 11, 24, 25, 33, 34) if compute else (2, 11, 30, 33, 34)
            require(a[1] in allowed, 'Unsupported resource or interpolation decoration')
            attrs.setdefault(a[0], {})[a[1]] = a[2] if len(a) > 2 else True
        elif op == 'MemberDecorate':
            require(a[2] == 35 and (compute or a[3] == 16 * a[1]), 'Expected an explicit member layout')
            offsets[a[0], a[1]] = a[3]
        elif op == 'TypeFloat':
            require(a[1] == 32, 'Only float32 is supported')
            types[a[0]] = ('float', 1)
        elif op == 'TypeBool':
            types[a[0]] = ('i1', 1)
        elif op == 'TypeInt':
            require(a[1] == 32, 'Only 32-bit integer indices are supported')
            types[a[0]] = ('i32', 1)
        elif op == 'TypeVector':
            require(2 <= a[2] <= 4, 'Invalid vector size')
            types[a[0]] = (types[a[1]][0], a[2])
        elif op == 'TypeImage' and compute:
            require(types[a[1]] == ('float', 1) and a[2:] in ((1, 2, 0, 0, 2, 4), (1, 0, 0, 0, 2, 4)),
                    'Expected a 2D RGBA8 storage image')
            types[a[0]] = ('storage_image', 1)
        elif op == 'TypeImage':
            require(types[a[1]] == ('float', 1) and a[2:] in ((1, 2, 0, 0, 1, 0), (1, 0, 0, 0, 1, 0)),
                    'Only a non-array 2D float texture is supported')
            types[a[0]] = ('image', 1)
        elif op == 'TypeSampledImage':
            require(types[a[1]][0] == 'image', 'Invalid sampled image')
            types[a[0]] = ('sampler', 1)
        elif op == 'TypeRuntimeArray' and compute:
            types[a[0]] = ('array', types[a[1]])
        elif op == 'TypeStruct' and compute:
            types[a[0]] = ('struct', a[0], a[1:])
        elif op == 'TypeStruct':
            require(2 <= len(a) <= 17 and attrs[a[0]].get(2), 'Expected a uniform block')
            require(all(types[t] == ('float', 4) and (a[0], i) in offsets
                        for i, t in enumerate(a[1:])), 'Uniform block must contain float4 registers')
            types[a[0]] = ('block', len(a) - 1)
        elif op == 'TypePointer':
            types[a[0]] = ('pointer', a[1], a[2])
        elif op == 'Variable':
            require(len(a) == 3 and types[a[0]][:2] == ('pointer', a[2]), 'Invalid variable')
            decl, dec = types[types[a[0]][2]], attrs[a[1]]
            if compute:
                compute.declare(a[1], decl, dec, a[2], types, attrs, offsets)
            elif a[2] in (1, 3):
                semantic = 'position' if dec.get(11) == 0 else dec.get(30)
                require(semantic is not None and decl[0] == 'float', 'Unsupported stage interface')
                resources[a[1]] = ('in' if a[2] == 1 else 'out', semantic, decl[1])
            else:
                require(stage == 4 and dec.get(34) == 0, 'Expected descriptor set 0 in fragment stage')
                if a[2] == 0 and dec.get(33) in (0, 1) and decl[0] == 'sampler':
                    resources[a[1]] = ('sample', dec[33], 1)
                elif a[2] == 2 and dec.get(33) in (1, 2) and decl[0] == 'block':
                    uniform_bytes = 16 * decl[1]
                    resources[a[1]] = ('block', dec[33], uniform_bytes)
                else:
                    raise ValueError('Expected combined samplers at 0 and 1, then a UBO')
        elif op in ('ConstantTrue', 'ConstantFalse'):
            values[a[1]] = ['true' if op == 'ConstantTrue' else 'false']
        elif op == 'Constant':
            values[a[1]] = [word_float(a[2]) if types[a[0]][0] == 'float' else str(a[2])]
        elif op == 'ConstantComposite':
            values[a[1]] = sum((values[x] for x in a[2:]), [])
        elif op == 'Function':
            require(a[1] == entry and not funcs, 'Only an inlined shader is supported')
        elif op != 'FunctionEnd':
            funcs.append((op, a))
    require(entry and funcs and funcs[0][0] == 'Label', 'Missing entry point')
    require(len(set(resources.values())) == len(resources), 'Overlapping resources')
    return funcs, types, values, resources, glsl, uniform_bytes


def check_vertex(data):
    """Only substitute the native fetch VS when every output is proven to pass through."""
    ops, _, values, resources, _, _ = module(data, 0)
    inputs = {0: ['x', 'y'], 1: ['u', 'v'], 2: ['r', 'g', 'b', 'a']}
    outputs = {}
    for op, a in ops:
        if op in ('Label', 'Return'):
            continue
        if op == 'Load':
            role, slot, width = resources[a[2]]
            require(role == 'in' and width == len(inputs[slot]), 'Invalid vertex input')
            values[a[1]] = inputs[slot]
        elif op == 'CompositeConstruct':
            values[a[1]] = sum((values[x] for x in a[2:]), [])
        elif op == 'Store':
            role, slot, width = resources[a[0]]
            require(role == 'out' and slot not in outputs, 'Invalid vertex output')
            outputs[slot] = values[a[1]]
        else:
            raise ValueError(f'Non-passthrough vertex operation {op}')
    require(outputs == {'position': ['x', 'y', word_float(0), word_float(0x3f800000)],
                        0: inputs[1], 1: inputs[2]}, 'Incompatible vertex shader')


def lower(data, compute=None):
    ops, types, values, bindings, glsl, uniform_bytes = module(data, 5 if compute else 4, compute)
    table = ('sample', 1, 1) in bindings.values()
    targets = 2 if ('out', 1, 4) in bindings.values() else 1
    allowed = {('in', 0, 2), ('in', 1, 4), ('out', 0, 4), ('out', 1, 4),
               ('sample', 0, 1), ('sample', 1, 1), ('block', 2 if table else 1, uniform_bytes)}
    require(set(bindings.values()) <= allowed, 'Unsupported fragment interface')
    require(compute or ('out', 0, 4) in bindings.values(), 'Missing color 0')
    user = 'ptr addrspace(4) inreg %table, i32 inreg %pad0, i32 inreg %pad1' if table else '<4 x i32> inreg %buffer'
    code = [START, compute.signature() if compute else PS.format(user=user)]
    serial = itertools.count()
    stores, jumps, phis = {}, {}, {}
    label, return_block = None, None

    def emit(expr):
        var = f'%t{next(serial)}'
        code.append(f'  {var} = {expr}')
        return var

    def one(var):
        scalar, = values[var]
        return scalar

    def interp(attr, channel):
        tail = f'i32 {channel}, i32 {attr}, i32 %mask'
        p = emit(f'call float @llvm.amdgcn.interp.p1(float %i, {tail})')
        return emit(f'call float @llvm.amdgcn.interp.p2(float {p}, float %j, {tail})')

    def vector4(expr):
        var = emit(expr)
        return [emit(f'extractelement <4 x float> {var}, i32 {i}') for i in range(4)]

    def combine(items, opcode, kind):
        total = items[0]
        for x in items[1:]:
            total = emit(f'{opcode} {kind} {total}, {x}')
        return total

    def builtin(opcode, args):
        def call(op, *parts):
            operands = ', '.join('float ' + x for x in parts)
            return emit(f'call float @llvm.{op}.f32({operands})')
        def alu(op, x, y):
            return emit(f'{op} float {x}, {y}')
        def fraction(x):
            return alu('fsub', x, call('floor', x))
        def unit(x):
            return call('minnum', call('maxnum', x, '0.0'), '1.0')
        if opcode == 10:
            return fraction(*args)
        if opcode in (13, 14):
            # The GCN sin/cos instructions take turns in the interval [-1, 1].
            turns = alu('fmul', args[0], word_float(0x3e22f983))
            return call('amdgcn.sin' if opcode == 13 else 'amdgcn.cos', fraction(turns))
        if opcode == 27:
            return call('exp2', alu('fmul', args[0], word_float(0x3fb8aa3b)))
        if opcode == 43:
            x, low, high = args
            return call('minnum', call('maxnum', x, low), high)
        if opcode == 46:
            a, b, t = args
            return alu('fadd', a, alu('fmul', alu('fsub', b, a), t))
        if opcode == 49:
            lo, hi, x = args
            t = unit(alu('fmul', alu('fsub', x, lo), call('amdgcn.rcp', alu('fsub', hi, lo))))
            return alu('fmul', alu('fmul', t, t), alu('fsub', '3.0', alu('fmul', '2.0', t)))
        name = {3: 'trunc', 4: 'fabs', 8: 'floor', 9: 'ceil', 29: 'exp2', 30: 'log2',
                31: 'sqrt', 37: 'minnum', 40: 'maxnum'}.get(opcode)
        require(name, f'Unsupported GLSL.std.450 operation {opcode}')
        return call(name, *args)

    def write_color(slot, color):
        r, g, b, a = color
        rg = emit(f'call <2 x half> @llvm.amdgcn.cvt.pkrtz(float {r}, float {g})')
        ba = emit(f'call <2 x half> @llvm.amdgcn.cvt.pkrtz(float {b}, float {a})')
        done = 'true' if slot + 1 == targets else 'false'
        code.append(f'  call void @llvm.amdgcn.exp.compr.v2f16(i32 {slot}, i32 15, <2 x half> {rg}, <2 x half> {ba}, i1 {done}, i1 true)')

    for op, a in ops:
        if op in ('LoopMerge', 'SelectionMerge'):
            continue
        if op == 'Label':
            first = label is None
            label, = a
            code.append(f'b{label}:')
            if first and table:
                code += [
                    '  %texture1 = load <8 x i32>, ptr addrspace(4) %table, align 16',
                    '  %samplerPtr = getelementptr i32, ptr addrspace(4) %table, i32 8',
                    '  %sampler1 = load <4 x i32>, ptr addrspace(4) %samplerPtr, align 16',
                    '  %bufferPtr = getelementptr i32, ptr addrspace(4) %table, i32 12',
                    '  %buffer = load <4 x i32>, ptr addrspace(4) %bufferPtr, align 16'
                ]
            continue
        if op == 'Store':
            if compute:
                pointer, value = a
                compute.store(pointer, values[value], code, emit)
                continue
            role, slot, width = bindings[a[0]]
            colors = stores.setdefault(label, {})
            require(role == 'out' and width == 4 and slot not in colors, 'Expected distinct color outputs')
            colors[slot] = values[a[1]]
            continue
        if op == 'ImageWrite' and compute:
            image, coord, color = a
            compute.write_image(one(image), values[coord], values[color], code, emit)
            continue
        if op == 'Return':
            require(return_block is None, 'Expected a single shared return block')
            return_block = label
            if compute:
                code.append('  ret void')
                continue
            require(all(len(row) == targets for row in stores.values()), 'Missing color attachment on a return path')
            if label in stores:
                require(len(stores) == 1, 'Ambiguous output')
                colors = stores[label]
            else:
                pred = {src for src, dest in jumps.items() if label in dest}
                require(pred and pred == set(stores), 'Missing color on a return path')
                colors = [[emit('phi float ' + ', '.join(f'[ {row[slot][i]}, %b{src} ]' for src, row in stores.items()))
                           for i in range(4)] for slot in range(targets)]
            for slot in range(targets):
                write_color(slot, colors[slot])
            code.append('  ret void')
            continue
        if op in ('Branch', 'Switch'):
            # Slang wraps inlined early returns in a switch with only a default edge.
            require(op == 'Branch' or len(a) == 2, 'Only a default switch edge is supported')
            jumps[label] = (a[-1],)
            code.append(f'  br label %b{a[-1]}')
            continue
        if op == 'BranchConditional':
            jumps[label] = a[1:3]
            code.append(f'  br i1 {one(a[0])}, label %b{a[1]}, label %b{a[2]}')
            continue

        typ, dst, *args = a
        if op == 'AccessChain':
            if compute:
                compute.access(dst, args, one, emit)
                continue
            block, index = args
            offset = int(one(index)) * 16
            require(bindings[block][0] == 'block' and 0 <= offset <= uniform_bytes - 16,
                    'Expected an in-range constant-buffer index')
            bindings[dst] = ('constant', offset, 4)
            continue
        kind, width = types[typ]
        if op == 'Load' and compute:
            ptr, = args
            result = compute.load(ptr, types[typ], emit)
        elif op == 'Load':
            ptr, = args
            role, index, n = bindings[ptr]
            require(n == width, 'Load width mismatch')
            if role == 'in':
                result = [interp(index, i) for i in range(width)]
            elif role == 'constant':
                result = vector4(f'call <4 x float> @llvm.amdgcn.s.buffer.load.v4f32(<4 x i32> %buffer, i32 {index}, i32 0)')
            elif role == 'sample':
                result = ['texture1' if index else 'texture']
            else:
                raise ValueError(f'Unsupported load from {role}')
        elif op in ('ImageSampleImplicitLod', 'ImageSampleExplicitLod'):
            image, xy, *flags = args
            require(one(image) in ('texture', 'texture1'), 'Expected a combined sampler')
            source = '1' if one(image) == 'texture1' else ''
            implicit = op == 'ImageSampleImplicitLod' and flags in ([], [0])
            explicit = op == 'ImageSampleExplicitLod' and len(flags) == 2 and flags[0] == 2
            require(implicit or explicit, 'Expected implicit sampling or an explicit scalar LOD')
            x, y = values[xy]
            suffix = '.l' if explicit else ''
            lod = f', float {one(flags[1])}' if explicit else ''
            result = vector4(f'call <4 x float> @llvm.amdgcn.image.sample{suffix}.2d.v4f32.f32('
                             f'i32 15, float {x}, float {y}{lod}, <8 x i32> %texture{source}, <4 x i32> %sampler{source}, '
                             'i1 false, i32 0, i32 0)')
        elif op == 'VectorShuffle':
            x, y, *indices = args
            src = values[x] + values[y]
            result = [src[i] for i in indices]
        elif op == 'CompositeConstruct':
            result = sum((values[x] for x in args), [])
        elif op == 'CompositeExtract':
            src, index = args
            result = [values[src][index]]
        elif op == 'CompositeInsert':
            item, src, index = args
            result = list(values[src])
            result[index] = one(item)
        elif op == 'ExtInst':
            ext, opcode, *items = args
            require(ext == glsl, 'Unsupported extension set')
            result = [builtin(opcode, operands) for operands in zip(*(values[x] for x in items), strict=True)]
        elif op == 'FNegate':
            result = [emit(f'fneg float {x}') for x in values[args[0]]]
        elif op in CONVERT:
            result = [emit(f'{CONVERT[op]} {x} to {kind}') for x in values[args[0]]]
        elif op in INT_ALU:
            left, right = (values[x] for x in args)
            result = [emit(f'{INT_ALU[op]} i32 {x}, {y}') for x, y in zip(left, right, strict=True)]
        elif op == 'FDiv':
            # The GFX7 sprite profile permits reciprocal multiplication. shadPS4
            # v0.21 lacks the V_DIV_SCALE/FMAS/FIXUP sequence from strict fdiv.
            lhs, rhs = (values[x] for x in args)
            result = []
            for x, y in zip(lhs, rhs, strict=True):
                rcp = emit(f'call float @llvm.amdgcn.rcp.f32(float {y})')
                result.append(emit(f'fmul float {x}, {rcp}'))
        elif op in ALU or op in ('VectorTimesScalar', 'Dot'):
            left, right = (values[x] for x in args)
            if op == 'VectorTimesScalar':
                right = right * width
            alu = ALU.get(op, 'fmul')
            result = [emit(f'{alu} float {x}, {y}') for x, y in zip(left, right, strict=True)]
            if op == 'Dot':
                result = [combine(result, 'fadd', 'float')]
        elif op in ('Any', 'All'):
            result = [combine(values[args[0]], 'or' if op == 'Any' else 'and', 'i1')]
        elif op == 'LogicalNot':
            result = [emit(f'xor i1 {x}, true') for x in values[args[0]]]
        elif op == 'Select':
            cond, left, right = (values[x] for x in args)
            if len(cond) == 1:
                cond = cond * width
            result = [emit(f'select i1 {c}, {kind} {x}, {kind} {y}') for c, x, y in zip(cond, left, right, strict=True)]
        elif op == 'Phi':
            # Resolve loop-carried forward references once every block has been lowered.
            result = []
            for i in range(width):
                phis[len(code)] = (args, i)
                result.append(emit(f'phi {kind} '))
        else:
            raise ValueError(f'Unsupported operation {op}')
        require(len(result) == width, f'Width mismatch in {op}')
        values[dst] = result

    for pos, (args, channel) in phis.items():
        code[pos] += ', '.join(f'[ {values[x][channel]}, %b{label} ]'
                               for x, label in zip(args[::2], args[1::2], strict=True))
    require(return_block is not None, 'No shader return')
    code.append('}' if compute else END)
    return '\n'.join(code) + '\n', uniform_bytes, table, targets

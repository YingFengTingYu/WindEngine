"""Append GNM graphics and compute variants. Only compile trusted WindFX assets."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import struct
import sys

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE.parent))
from generate import program
from spirv import check_vertex, lower, require
from compute import ComputeInterface

def toolchain():
    import llvmlite
    import llvmlite.binding as llvm
    require(llvmlite.__version__ == '0.47.0' and llvm.llvm_version_info == (20, 1, 8),
            'Expected llvmlite 0.47.0 with LLVM 20.1.8')
    llvm.initialize_all_targets()
    llvm.initialize_all_asmprinters()
    target = llvm.Target.from_triple('amdgcn-amd-amdpal')
    return llvm, target.create_target_machine(cpu='gfx700', opt=2)


def compile_vertex(src):
    check_vertex(src)
    text = (HERE.parent / 'sprite.h').read_text(encoding='ascii')
    vs = text.split('sprite_vs[] = {', 1)[1].split('};', 1)[0]
    words = [int(x, 16) for x in re.findall(r'0x([0-9a-f]{8})u', vs)]
    require(words and words[0] == 0xBEEB03FF, 'Invalid built-in vertex program')
    return struct.pack(f'<{len(words)}I', *words)


def compile_shader(src, tools, reflection):
    llvm, machine = tools
    compute = ComputeInterface(reflection) if reflection['stage'] == 'Compute' else None
    ir, constant_bytes, table, targets = lower(src, compute)
    module = llvm.parse_assembly(ir)
    module.verify()
    # AMDGPU lowering rewrites the module. Never run it twice on the same IR.
    asm = machine.emit_assembly(module.clone())
    obj = machine.emit_object(module)
    with llvm.ObjectFileRef.from_data(obj) as binary:
        sections = {s.name(): s.data() for s in binary.sections() if s.name()}
    require(not any(s.startswith(b'.rel') for s in sections), 'Unresolved shader relocation')
    require(re.search(r'\.scratch_memory_size:\s*0\s', asm), 'Shader requires scratch storage')
    register = 'COMPUTE_PGM_RSRC1' if compute else 'SPI_SHADER_PGM_RSRC1_PS'
    resource = int(re.search(rf"\({register}\)'\s*:\s*(0x[0-9a-f]+)", asm)[1], 16)
    require(resource & ~0x3ff == 0x2f0000, 'Unexpected shader mode')
    code = program(sections[b'.text'], 4 if compute else 0)
    require(len(code) <= 16384, 'Shader exceeds the 16 KiB profile')
    stage = 'CS' if compute else 'PS'
    print(f'{stage} {len(code)} bytes  SGPR blocks={1 + ((resource >> 6) & 15)}  '
          f'VGPR blocks={1 + (resource & 63)}  constants={constant_bytes} bytes')
    if compute:
        return struct.pack('<4s7I', b'GCS1', resource & 0x3ff, len(code), compute.layout, *compute.group, 0) + code
    if table or targets > 1:
        layout = (int(table) << 16) | ((targets - 1) << 17)
        return struct.pack('<4sIII', b'GPS2', layout | (resource & 0x3ff), constant_bytes, len(code)) + code
    return struct.pack('<4sIII', b'GPS1', resource & 0x3ff, constant_bytes, len(code)) + code


def variant(src, code):
    fmt = 'gfx700-compute' if src['stage'] == 'Compute' else 'gfx700-sprite'
    return dict(src, backend='gnm', format=fmt, profile='ps4-gfx7',
                minimumApiVersion=1, maximumApiVersion=1, codeKind='Binary',
                dataLength=len(code))


def convert(data, tools):
    magic, version, header_size, total, start, size, base, length = struct.unpack_from('<8I', data)
    require((magic, version, header_size, total, start) == (0x32584650, 1, 64, len(data), 64),
            'Unsupported WindFX header')
    require(start + size <= base and base + length == total, 'Invalid WindFX directory')
    manifest, payload = data[start:start + size], data[base:]
    require(hashlib.sha256(manifest + payload).digest() == data[32:64], 'WindFX checksum mismatch')
    doc = json.loads(manifest)
    packed = bytearray()
    cache = {}

    def append(shader, code):
        packed.extend(bytes((-len(packed)) % 4))
        shader['dataOffset'] = len(packed)
        packed.extend(code)

    passes = 0
    for technique in doc['techniques']:
        for p in technique['passes']:
            original = [s for s in p['shaders'] if s['backend'].lower() != 'gnm']
            compiled = {}
            for s in original:
                start = s['dataOffset']
                count = s['dataLength']
                require(0 <= start < len(payload) and 0 < count <= len(payload) - start, 'Invalid shader span')
                src = payload[start:start + count]
                append(s, src)
                if (s['backend'], s['format'], s['codeKind']) != ('vulkan', 'spirv', 'Binary'):
                    continue
                stage = s['stage']
                require(stage in ('Vertex', 'Fragment', 'Compute') and stage not in compiled,
                        'Expected a single SPIR-V shader per stage')
                key = stage, src, json.dumps(s.get('parameters')), json.dumps(s.get('threadGroupSize'))
                if key not in cache:
                    cache[key] = compile_vertex(src) if stage == 'Vertex' else compile_shader(src, tools, s)
                code = cache[key]
                compiled[stage] = variant(s, code), code
            if original:
                require(set(compiled) in ({'Vertex', 'Fragment'}, {'Compute'}), 'Missing Vulkan graphics or compute stage')
                passes += 1
            p['shaders'] = original
            for out, blob in compiled.values():
                append(out, blob)
                p['shaders'].append(out)
    require(passes > 0, 'No compatible WindFX passes found')
    manifest = json.dumps(doc, ensure_ascii=False, allow_nan=False, separators=(',', ':')).encode('utf-8')
    offset = (64 + len(manifest) + 15) & ~15
    header = struct.pack('<8I', magic, version, 64, offset + len(packed), 64, len(manifest), offset, len(packed))
    digest = hashlib.sha256(manifest + packed).digest()
    print(f'{passes} passes  {len(cache)} unique shaders')
    return header + digest + manifest + bytes(offset - 64 - len(manifest)) + packed


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('input', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--check', action='store_true')
    options = parser.parse_args()
    require(options.input.resolve() != options.output.resolve() or options.check, 'Choose a separate output path')
    result = convert(options.input.read_bytes(), toolchain())
    if options.check:
        require(options.output.read_bytes() == result, 'WindFX GNM variants are stale')
    else:
        options.output.write_bytes(result)
    print('sha256', hashlib.sha256(result).hexdigest())


if __name__ == '__main__':
    main()

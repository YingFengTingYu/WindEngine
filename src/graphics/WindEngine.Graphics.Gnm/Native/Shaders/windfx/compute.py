"""Check reflected compute resources and lower their SPIR-V accesses to GFX7 descriptors."""

KINDS = {'ConstantBuffer': 1, 'StorageBuffer': 2, 'ReadWriteStorageBuffer': 3, 'StorageImageRgba8': 4}


def require(condition, message):
    if not condition:
        raise ValueError(message)


class ComputeInterface:
    def __init__(self, shader):
        self.group = tuple(shader['threadGroupSize'])
        x, y, z = self.group
        require(0 < x <= 1024 and 0 < y <= 1024 and 0 < z <= 64 and x * y * z <= 1024,
                'Unsupported compute workgroup size')
        self.parameters = {}
        self.layout = 0
        words = 0
        for field in shader['parameters']:
            kind, slot = KINDS.get(field['type']), field['binding']
            require(kind and field['space'] == 0 and 0 <= slot < 8 and slot not in self.parameters,
                    f'Invalid GNM compute binding for {field["name"]}')
            self.parameters[slot] = kind, field['size']
            self.layout |= kind << (4 * slot)
            words += 8 if kind == 4 else 4
        require(0 < words <= 16, 'Compute descriptors must fit in 16 user SGPRs')
        self.variables = {}
        self.accesses = {}
        self.seen = set()
        self.local_size = None

    def declare(self, var, decl, dec, storage, types, attrs, offsets):
        if storage == 1:
            builtin = dec.get(11)
            require(builtin in (26, 27, 28) and decl == ('i32', 3),
                    'Expected WorkgroupId, LocalInvocationId or GlobalInvocationId')
            self.variables[var] = ('invocation', builtin)
            return
        slot = dec.get(33)
        require(dec.get(34) == 0 and slot in self.parameters and slot not in self.seen,
                'Missing or duplicate reflected SPIR-V compute binding')
        kind, size = self.parameters[slot]
        if kind == 4:
            require(decl == ('storage_image', 1) and storage == 0, 'Expected a write-only RGBA8 image')
            self.variables[var] = ('image', slot)
        else:
            require(decl[0] == 'struct' and storage == 2, 'Expected a buffer struct in Uniform storage')
            _, block, members = decl
            if kind == 1:
                require(2 in attrs[block] and 0 < size <= 65536 and size % 16 == 0,
                        'Expected a constant buffer in multiples of 16 bytes')
                layout, end = [], 0
                for i, member in enumerate(members):
                    typ = types[member]
                    offset = offsets[block, i]
                    require(typ[0] in ('i32', 'float') and offset % 4 == 0 and
                            end <= offset <= size - 4 * typ[1], 'Invalid constant buffer member')
                    layout.append((offset, typ))
                    end = offset + 4 * typ[1]
                self.variables[var] = ('uniform', slot, layout)
            else:
                require(3 in attrs[block] and len(members) == 1 and offsets[block, 0] == 0,
                        'Expected a single storage buffer array')
                array, = members
                element = types[array]
                require(element[0] == 'array' and attrs[array].get(6) == size and size % 4 == 0 and
                        element[1][0] in ('i32', 'float') and 4 * element[1][1] <= size,
                        'Expected an array of scalar or vector storage elements with matching stride')
                require((24 in dec) == (kind == 2), 'Storage access differs from reflection')
                self.variables[var] = ('storage', slot, element[1])
        self.seen.add(slot)

    def signature(self):
        require(self.local_size == self.group, 'Compute local size differs from WindFX reflection')
        require(self.seen == self.parameters.keys(), 'Reflected compute resource missing from the shader')
        args = [f'<{8 if self.parameters[i][0] == 4 else 4} x i32> inreg %r{i}'
                for i in sorted(self.parameters)]
        args += ['i32 inreg %g' + a for a in 'xyz'] + ['i32 %l' + a for a in 'xyz']
        return 'define amdgpu_cs void @main(' + ', '.join(args) + ') {'

    def access(self, dst, args, one, emit):
        root, member, *indices = args
        decl = self.variables[root]
        slot, field = decl[1], int(one(member))
        if decl[0] == 'uniform':
            require(0 <= field < len(decl[2]), 'Invalid constant member')
            offset, typ = decl[2][field]
            offset = str(offset)
        else:
            require(decl[0] == 'storage' and field == 0 and indices, 'Expected a storage buffer index')
            index = one(indices.pop(0))
            stride = self.parameters[slot][1]
            offset = emit(f'mul i32 {index}, {stride}')
            typ = decl[2]
        if indices:
            index, = indices
            component = int(one(index))
            require(0 <= component < typ[1], 'Invalid vector component')
            offset = emit(f'add i32 {offset}, {4 * component}')
            typ = (typ[0], 1)
        self.accesses[dst] = (slot, offset, typ)

    def load(self, ptr, typ, emit):
        if ptr in self.variables:
            role, value = self.variables[ptr][:2]
            if role == 'image':
                require(typ == ('storage_image', 1), 'Invalid storage image load')
                return [f'%r{value}']
            require(role == 'invocation' and typ == ('i32', 3), 'Invalid compute builtin load')
            if value == 26:
                return ['%g' + a for a in 'xyz']
            if value == 27:
                return ['%l' + a for a in 'xyz']
            base = [emit(f'mul i32 %g{a}, {n}') for a, n in zip('xyz', self.group, strict=True)]
            return [emit(f'add i32 {b}, %l{a}') for a, b in zip('xyz', base, strict=True)]

        slot, offset, declared = self.accesses[ptr]
        require(typ == declared, 'Buffer load type mismatch')
        scalar, width = declared
        values = []
        for i in range(width):
            part = offset if i == 0 else emit(f'add i32 {offset}, {4 * i}')
            data = emit(f'call i32 @llvm.amdgcn.raw.buffer.load.i32(<4 x i32> %r{slot}, i32 {part}, i32 0, i32 0)')
            values.append(emit(f'bitcast i32 {data} to float') if scalar == 'float' else data)
        return values

    def store(self, ptr, data, code, emit):
        slot, offset, (scalar, width) = self.accesses[ptr]
        require(self.parameters[slot][0] == 3 and len(data) == width,
                'Cannot write a read-only buffer or a value with the wrong width')
        for i, value in enumerate(data):
            part = offset if i == 0 else emit(f'add i32 {offset}, {4 * i}')
            if scalar == 'float':
                value = emit(f'bitcast float {value} to i32')
            code.append(f'  call void @llvm.amdgcn.raw.buffer.store.i32(i32 {value}, <4 x i32> %r{slot}, '
                        f'i32 {part}, i32 0, i32 0)')

    def write_image(self, image, coord, values, code, emit):
        x, y = coord
        require(len(values) == 4 and image in {f'%r{i}' for i, pair in self.parameters.items() if pair[0] == 4},
                'Expected 2D storage image and RGBA color')
        rgba = 'poison'
        for i, v in enumerate(values):
            rgba = emit(f'insertelement <4 x float> {rgba}, float {v}, i32 {i}')
        code.append(f'  call void @llvm.amdgcn.image.store.2d.v4f32.i32(<4 x float> {rgba}, i32 15, '
                    f'i32 {x}, i32 {y}, <8 x i32> {image}, i32 0, i32 0)')

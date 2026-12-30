"""Minimal Mach-O 64-bit parser shared by converter and verifier."""
import struct

LC_SEGMENT_64 = 0x19
LC_SYMTAB = 0x2
LC_DYSYMTAB = 0xb
LC_UUID = 0x1b
LC_DYLD_INFO_ONLY = 0x80000022


def u32(b, o): return struct.unpack_from('<I', b, o)[0]
def s32(b, o): return struct.unpack_from('<i', b, o)[0]
def u64(b, o): return struct.unpack_from('<Q', b, o)[0]
def p64(b, o, v): struct.pack_into('<Q', b, o, v)
def p32(b, o, v): struct.pack_into('<I', b, o, v)


def parse_lcs(b):
    ncmds = u32(b, 16)
    off = 32
    lcs = []
    for _ in range(ncmds):
        cmd, cmdsize = struct.unpack_from('<II', b, off)
        lcs.append((cmd, off, cmdsize))
        off += cmdsize
    return lcs


def parse_segments(b):
    segs = []
    for cmd, off, cs in parse_lcs(b):
        if cmd != LC_SEGMENT_64:
            continue
        nsects = u32(b, off + 64)
        vmaddr, vmsize = u64(b, off + 24), u64(b, off + 32)
        fileoff, filesize = u64(b, off + 40), u64(b, off + 48)
        maxprot, initprot = struct.unpack_from('<ii', b, off + 56)
        flags = u32(b, off + 68)
        name = b[off + 8:off + 24].split(b'\0')[0].decode()
        sections = []
        so = off + 72
        for _ in range(nsects):
            sect = b[so:so + 16].split(b'\0')[0].decode()
            sseg = b[so + 16:so + 32].split(b'\0')[0].decode()
            addr, size = u64(b, so + 32), u64(b, so + 40)
            offset = u32(b, so + 48)
            align, reloff, nreloc, sflags = struct.unpack_from('<IIII', b, so + 52)
            rsv1, rsv2 = struct.unpack_from('<II', b, so + 68)
            sections.append(dict(sect=sect, seg=sseg, addr=addr, size=size, offset=offset,
                                 align=align, reloff=reloff, nreloc=nreloc, flags=sflags,
                                 rsv1=rsv1, rsv2=rsv2, raw_off=so, seg_name=name))
            so += 80
        segs.append(dict(name=name, vmaddr=vmaddr, vmsize=vmsize, fileoff=fileoff,
                         filesize=filesize, maxprot=maxprot, initprot=initprot,
                         flags=flags, nsects=nsects, sections=sections, raw_off=off))
    return segs


def read_symtab(b):
    lcs = parse_lcs(b)
    sym_lc = next(o for c, o, cs in lcs if c == LC_SYMTAB)
    symoff, nsyms, stroff, strsize = struct.unpack_from('<IIII', b, sym_lc + 8)
    syms = []
    for i in range(nsyms):
        so = symoff + i * 16
        n_strx, n_type, n_sect = struct.unpack_from('<IBB', b, so)
        n_desc, n_value = struct.unpack_from('<HQ', b, so + 6)
        name = b[stroff + n_strx:b.index(b'\0', stroff + n_strx)].decode('utf-8', 'replace') if n_strx < strsize else ''
        syms.append(dict(name=name, type=n_type, sect=n_sect, desc=n_desc, value=n_value,
                         strx=n_strx))
    return syms, symoff, nsyms, stroff, strsize


def _uleb(stream, pos):
    v, s = 0, 0
    while True:
        x = stream[pos]; pos += 1
        v |= (x & 0x7f) << s
        if not (x & 0x80):
            return v, pos
        s += 7


def _sleb(stream, pos):
    v, s = 0, 0
    while True:
        x = stream[pos]; pos += 1
        v |= (x & 0x7f) << s
        s += 7
        if not (x & 0x80):
            if x & 0x40:
                v -= (1 << s)
            return v, pos


def read_dyld_info(b):
    lcs = parse_lcs(b)
    dyld = next((o for c, o, cs in lcs if c == LC_DYLD_INFO_ONLY), None)
    segs = sorted(parse_segments(b), key=lambda s: s['vmaddr'])
    rebases, binds, lazy_binds = [], {}, {}
    if dyld is None:
        return rebases, binds, lazy_binds
    rb_off, rb_sz = struct.unpack_from('<II', b, dyld + 8)
    bd_off, bd_sz = struct.unpack_from('<II', b, dyld + 16)
    lz_off, lz_sz = struct.unpack_from('<II', b, dyld + 32)  # lazy at +32 (weak at +24)

    stream = b[rb_off:rb_off + rb_sz]
    pos = 0; cur_seg_vm = 0; cur_off = 0
    while pos < len(stream):
        byte = stream[pos]; pos += 1
        op, imm = byte & 0xF0, byte & 0x0F
        if byte == 0x00 or op == 0x10:  # DONE / SET_TYPE_IMM
            continue
        if op == 0x20:  # SET_SEGMENT_AND_OFFSET_ULEB
            val, pos = _uleb(stream, pos)
            cur_seg_vm = segs[imm]['vmaddr'] if imm < len(segs) else 0
            cur_off = val
        elif op == 0x30:  # ADD_ADDR_ULEB
            val, pos = _uleb(stream, pos)
            cur_off += val
        elif op == 0x40:  # ADD_ADDR_IMM_SCALED
            cur_off += imm * 8
        elif op == 0x50:  # DO_REBASE_IMM_TIMES
            for _ in range(imm):
                rebases.append(cur_seg_vm + cur_off); cur_off += 8
        elif op == 0x60:  # DO_REBASE_ULEB_TIMES
            cnt, pos = _uleb(stream, pos)
            for _ in range(cnt):
                rebases.append(cur_seg_vm + cur_off); cur_off += 8
        elif op == 0x70:  # DO_REBASE_ADD_ADDR_ULEB
            rebases.append(cur_seg_vm + cur_off)
            val, pos = _uleb(stream, pos)
            cur_off += val + 8
        elif op == 0x80:  # DO_REBASE_ULEB_TIMES_SKIPPING_ULEB
            cnt, pos = _uleb(stream, pos)
            skip, pos = _uleb(stream, pos)
            for _ in range(cnt):
                rebases.append(cur_seg_vm + cur_off); cur_off += skip + 8
        else:
            raise RuntimeError(f'Unknown rebase opcode {byte:#x}')

    def decode_binds_exact(stream, tmap):
        pos = 0; cur_seg_vm = 0; cur_off = 0; sym = ''
        while pos < len(stream):
            byte = stream[pos]; pos += 1
            op, imm = byte & 0xF0, byte & 0x0F
            if byte == 0x00:  # DONE
                continue
            if op == 0x10:  # SET_DYLIB_ORDINAL_IMM
                pass
            elif op == 0x20:  # SET_DYLIB_ORDINAL_ULEB
                _, pos = _uleb(stream, pos)
            elif op == 0x30:  # SET_DYLIB_SPECIAL_IMM
                pass
            elif op == 0x40:  # SET_SYMBOL_TRAILING_FLAGS_IMM
                p0 = pos
                while stream[pos] != 0: pos += 1
                sym = stream[p0:pos].decode('utf-8', 'replace'); pos += 1
            elif op == 0x50:  # SET_TYPE_IMM
                pass
            elif op == 0x60:  # SET_ADDEND_SLEB
                _, pos = _sleb(stream, pos)
            elif op == 0x70:  # SET_SEGMENT_AND_OFFSET_ULEB
                val, pos = _uleb(stream, pos)
                cur_seg_vm = segs[imm]['vmaddr'] if imm < len(segs) else 0
                cur_off = val
            elif op == 0x80:  # ADD_ADDR_ULEB (two's complement signed delta allowed)
                val, pos = _uleb(stream, pos)
                if val >= (1 << 63): val -= (1 << 64)
                cur_off = (cur_off + val) & 0xFFFFFFFFFFFFFFFF
            elif op == 0x90:  # DO_BIND
                tmap[(cur_seg_vm + cur_off) & 0xFFFFFFFFFFFFFFFF] = sym
                cur_off += 8
            elif op == 0xa0:  # DO_BIND_ADD_ADDR_ULEB
                tmap[(cur_seg_vm + cur_off) & 0xFFFFFFFFFFFFFFFF] = sym
                val, pos = _uleb(stream, pos)
                if val >= (1 << 63): val -= (1 << 64)
                cur_off = (cur_off + val + 8) & 0xFFFFFFFFFFFFFFFF
            elif op == 0xb0:  # DO_BIND_ADD_ADDR_IMM_SCALED
                tmap[(cur_seg_vm + cur_off) & 0xFFFFFFFFFFFFFFFF] = sym
                cur_off = (cur_off + imm * 8 + 8) & 0xFFFFFFFFFFFFFFFF
            elif op == 0xc0:  # DO_BIND_ULEB_TIMES_SKIPPING_ULEB
                cnt, pos = _uleb(stream, pos)
                skip, pos = _uleb(stream, pos)
                for _ in range(cnt):
                    tmap[(cur_seg_vm + cur_off) & 0xFFFFFFFFFFFFFFFF] = sym
                    cur_off = (cur_off + skip + 8) & 0xFFFFFFFFFFFFFFFF
            elif op == 0xd0:  # BIND_OPCODE_THREADED (unused in non-chained lld)
                raise RuntimeError('Unexpected THREADED bind opcode')
            else:
                raise RuntimeError(f'Unknown bind opcode {byte:#x} at {pos-1}')
    decode_binds_exact(b[bd_off:bd_off + bd_sz], binds)
    decode_binds_exact(b[lz_off:lz_off + lz_sz], lazy_binds)
    return rebases, binds, lazy_binds

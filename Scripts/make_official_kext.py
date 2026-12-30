#!/usr/bin/env python3
"""Convert lld `-bundle` kext output into official 6-LC MH_KEXT_BUNDLE (OpenCore 1.0.8)."""
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from macho_common import (LC_SEGMENT_64, LC_SYMTAB, LC_DYSYMTAB, LC_UUID,
                          LC_DYLD_INFO_ONLY, u32, s32, u64, p64, p32,
                          parse_lcs, parse_segments, read_symtab, read_dyld_info)


def align_up(v, a): return (v + a - 1) & ~(a - 1)


def find_sec(secs, name):
    return next((s for s in secs if s['sect'] == name), None)


def convert(src_path, out_path):
    b = bytearray(open(src_path, 'rb').read())
    raw_segs = parse_segments(b)
    all_secs = []
    for s in sorted(raw_segs, key=lambda x: x['vmaddr']):
        all_secs.extend(s['sections'])

    text = find_sec(all_secs, '__text')
    stubs = find_sec(all_secs, '__stubs')
    la_ptr = find_sec(all_secs, '__la_symbol_ptr')
    print('raw segments:', [(s['name'], hex(s['vmaddr']), hex(s['fileoff']), hex(s['filesize']), hex(s['vmsize'])) for s in raw_segs])

    rebases, binds, lazy_binds = read_dyld_info(b)
    syms, symoff, nsyms, stroff, strsize = read_symtab(b)
    lcs = parse_lcs(b)
    dsym_off = next(o for c, o, cs in lcs if c == LC_DYSYMTAB)
    indirectsymoff = u32(b, dsym_off + 56)
    print(f'rebases={len(rebases)} binds={len(binds)} lazy_binds={len(lazy_binds)} raw_syms={nsyms} indirectsymoff={indirectsymoff:#x}')

    # Map __stubs slot VM address -> external symbol name via indirect symbol table.
    slot_to_name = {}
    if stubs:
        stub_size = stubs['rsv2'] or 6
        n_stubs = stubs['size'] // stub_size
        for i in range(n_stubs):
            si = u32(b, indirectsymoff + (stubs['rsv1'] + i) * 4)
            if si < len(syms):
                slot_to_name[stubs['addr'] + i * stub_size] = syms[si]['name']
    print('stub slots mapped:', len(slot_to_name))

    # 1. Convert all direct branches E8/E9 into __stubs into external BRANCH relocations.
    out_bytes = bytearray(b)
    branch_relocs = []
    t_off, t_addr, t_size = text['offset'], text['addr'], text['size']
    i = 0
    while i + 5 <= t_size:
        op = out_bytes[t_off + i]
        if op in (0xE8, 0xE9):
            disp = s32(out_bytes, t_off + i + 1)
            target = (t_addr + i + 5 + disp) & 0xFFFFFFFFFFFFFFFF
            if stubs and stubs['addr'] <= target < stubs['addr'] + stubs['size'] and (target - stubs['addr']) % (stubs['rsv2'] or 6) == 0:
                name = slot_to_name.get(target)
                if not name:
                    raise RuntimeError(f'No symbol mapped for stub {target:#x}')
                p32(out_bytes, t_off + i + 1, 0)
                branch_relocs.append((t_addr + i + 1, name))
                i += 5
                continue
        i += 1

    # 2. External data relocations from non-lazy bind table (exclude __la_symbol_ptr and dyld_stub_binder).
    la_lo = la_ptr['addr'] if la_ptr else 0
    la_hi = la_lo + (la_ptr['size'] if la_ptr else 0)
    data_relocs = []
    data_vm_set = set()
    for vm_a, name in sorted(binds.items()):
        if la_lo <= vm_a < la_hi or name == 'dyld_stub_binder':
            continue
        data_relocs.append((vm_a, name))
        data_vm_set.add(vm_a)

    # 3. Local relocations from rebase table excluding external bind addresses.
    # r_symbolnum = 1-based index of section containing the STORED target pointer.
    # Compute section indices in final segment order (merged non-LINKEDIT segments + LINKEDIT).
    non_le_secs = [s for s in sorted(all_secs, key=lambda x: x['addr']) if s['seg_name'] != '__LINKEDIT']
    # Determine order of segments in final layout: non-LE sorted by vmaddr, then LINKEDIT
    sorted_nonle_segs = sorted([s for s in raw_segs if s['name'] != '__LINKEDIT'], key=lambda x: x['vmaddr'])
    ordered_secs = []
    for sg in sorted_nonle_segs:
        ordered_secs.extend(sorted(sg['sections'], key=lambda x: x['addr']))
    le_raw = next((s for s in raw_segs if s['name'] == '__LINKEDIT'), None)
    le_secs = sorted(le_raw['sections'], key=lambda x: x['addr']) if le_raw else []
    ordered_secs = ordered_secs + le_secs

    def sect_index_for_addr(a):
        for idx, s in enumerate(ordered_secs, 1):
            if s['addr'] <= a < s['addr'] + max(s['size'], 1):
                return idx
        return None

    # read stored 64-bit value at a VM address (from raw file bytes, respecting section file offsets)
    def read_u64_at_vm(a):
        for s in ordered_secs:
            if s['offset'] != 0 and s['addr'] <= a and a + 8 <= s['addr'] + s['size']:
                fo = s['offset'] + (a - s['addr'])
                return struct.unpack_from('<Q', b, fo)[0]
        return None

    local_relocs = []
    skipped_local = 0
    for a in sorted(set(rebases)):
        if a in data_vm_set or (la_lo <= a < la_hi):
            continue  # skip external data slots and unused lazy pointer slots
        val = read_u64_at_vm(a)
        if val is None:
            skipped_local += 1
            continue
        tsec = sect_index_for_addr(val)
        if tsec is None:
            skipped_local += 1
            continue
        # Verify pointer lands in non-stub executable/readable area (not lazy pointer slots)
        if la_lo <= val < la_hi:
            skipped_local += 1
            continue
        local_relocs.append((a, tsec))

    # 4. Symbols: keep all defined N_SECT / N_ABS external symbols + all undefined external symbols.
    def is_undef_ext(s): return (s['type'] & 0x0e) == 0 and s['sect'] == 0 and (s['type'] & 0x10) == 0
    defs_ext = []
    seen_d = set()
    for s in syms:
        if (s['type'] & 0x0e) != 0 and (s['type'] & 0x01) != 0 and (s['type'] & 0xe0) == 0 and s['name'] not in seen_d:
            seen_d.add(s['name']); defs_ext.append(s)
    # Ensure required Apple lifecycle symbols are included if present in raw syms even if local
    req_names = {'__start', '__stop', '__realmain', '__antimain', '_kmod_info', '_start', '_stop'}
    for s in syms:
        if s['name'] in req_names and s not in defs_ext:
            s2 = dict(s); s2['type'] = s['type'] | 1
            defs_ext.append(s2)
    undefs_ext = [s for s in syms if is_undef_ext(s) and s['name'] != 'dyld_stub_binder']
    # Deduplicate undefined by name (keep first)
    seen_u = set(); u_dedup = []
    for s in undefs_ext:
        if s['name'] not in seen_u:
            seen_u.add(s['name']); u_dedup.append(s)
    undefs_ext = u_dedup
    have_u = {s['name'] for s in undefs_ext}
    for nm in sorted({n for _, n in branch_relocs} | {n for _, n in data_relocs} - have_u):
        if nm and nm not in have_u:
            undefs_ext.append(dict(name=nm, type=1, sect=0, desc=0, value=0, strx=0))
            have_u.add(nm)

    nextdefsym = len(defs_ext)
    iundefsym = nextdefsym
    nundefsym = len(undefs_ext)
    ordered_syms = defs_ext + undefs_ext
    sym_idx = {s['name']: idx for idx, s in enumerate(ordered_syms) if is_undef_ext(s) or True}

    # 5. Encode relocation entries: r_address = VM address (TEXT base = 0 verified later),
    #    little-endian bitfield word.
    loc_recs = []
    for a, sec_idx in sorted(local_relocs):
        w = (sec_idx & 0xFFFFFF)  # pcrel=0, length=3 (bits25..26 -> set below), extern=0, type=0
        w = (sec_idx & 0xFFFFFF) | (3 << 25)
        loc_recs.append((a, w))
    ext_data_recs = []
    for a, nm in sorted(data_relocs):
        w = (sym_idx[nm] & 0xFFFFFF) | (3 << 25) | (1 << 27)  # pcrel=0, len=3, ext=1, type=0
        ext_data_recs.append((a, w))
    ext_br_recs = []
    for a, nm in sorted(branch_relocs):
        w = (sym_idx[nm] & 0xFFFFFF) | (1 << 24) | (2 << 25) | (1 << 27) | (2 << 28)
        ext_br_recs.append((a, w))
    ext_recs = sorted(ext_data_recs + ext_br_recs, key=lambda x: x[0])
    loc_recs.sort(key=lambda x: x[0])

    # 6. Build new 3-segment layout: __TEXT (merged text-like segs with initprot r-x), __DATA (remaining non-LE), __LINKEDIT.
    # Group segments into __TEXT group (segments whose initprot has PROT_EXEC=4) and __DATA group (others non-LE).
    text_grp = [s for s in sorted_nonle_segs if (s['initprot'] & 4)]
    data_grp = [s for s in sorted_nonle_segs if not (s['initprot'] & 4)]
    groups = []
    for gname, grp in (('__TEXT', text_grp), ('__DATA', data_grp)):
        if not grp: continue
        secs_g = []
        for sg in grp: secs_g.extend(sg['sections'])
        vm_start = min(sg['vmaddr'] for sg in grp)
        vm_end = max(sg['vmaddr'] + sg['vmsize'] for sg in grp)
        fo_start = min(sg['fileoff'] for sg in grp if sg['filesize'] > 0)
        # file end of group from sections/segments with file content
        f_end = max(sg['fileoff'] + sg['filesize'] for sg in grp)
        prot = 5 if gname == '__TEXT' else 3
        groups.append(dict(name=gname, vmaddr=vm_start, vmsize=vm_end - vm_start,
                           fileoff=fo_start, filesize=f_end - fo_start,
                           maxprot=prot, initprot=prot, flags=0, sections=secs_g))
    # __TEXT vmaddr should be 0 (verify); file content offsets in raw stay identical because
    # merging adjacent segments with contiguous file ranges doesn't move any bytes.

    # Recompute section indices for the FINAL segment grouping (same as ordered_secs above).
    # Emit binary: copy segment file contents into a fresh buffer with padded page boundaries preserved.
    # Simplest safe approach: preserve original file offsets of all non-LINKEDIT content, set group
    # filesize to cover up to max section file offset+size within group (excluding zero-fill).
    out = bytearray(out_bytes)
    non_le_end = 0
    for g in groups:
        # trim filesize to actual file-backed section end (avoid pulling linkedit into group)
        fs_end = max((s['offset'] + s['size'] for s in g['sections'] if s['offset'] != 0 and (s['flags'] & 0xff) != 1), default=0)
        if g['name'] == '__TEXT':
            # include section header space / header start
            fs_end = max(fs_end, max(s['offset'] + s['size'] for s in g['sections'] if s['offset'] != 0))
        g['filesize'] = fs_end - g['fileoff']
        non_le_end = max(non_le_end, g['fileoff'] + g['filesize'])

    # Relocation & symbol & string tables go into __LINKEDIT file space:
    le_fo = align_up(non_le_end, 0x1000)
    # Pad file to le_fo
    if len(out) < le_fo:
        out += b'\0' * (le_fo - len(out))
    else:
        # Truncate anything past le_fo? Careful: original __LINKEDIT starts at some file offset;
        # if le_fo <= len(out), we overwrite starting at le_fo (original LE tables no longer referenced).
        out = out[:le_fo]

    # Physical table order matching official: locrel -> symtab -> extrel -> strtab (all inside __LINKEDIT).
    le_vm = align_up(max(g['vmaddr'] + g['vmsize'] for g in groups), 0x1000)
    loc_off_in_le = align_up(le_fo, 8)
    cur = loc_off_in_le
    loc_blob = b''.join(struct.pack('<iI', a, w) for a, w in loc_recs)
    cur = loc_off_in_le + len(loc_blob)
    symoff_new = align_up(cur, 8)
    # build string table
    strtab = bytearray(b'\0')
    sym_blob = bytearray()
    for s in ordered_syms:
        strx = len(strtab)
        strtab += s['name'].encode('utf-8') + b'\0'
        sym_blob += struct.pack('<IBBHQ', strx, s['type'], s['sect'], s['desc'], s['value'])
    cur = symoff_new + len(sym_blob)
    extreloff_new = align_up(cur, 8)
    ext_blob = b''.join(struct.pack('<iI', a, w) for a, w in ext_recs)
    stroff_new = extreloff_new + len(ext_blob)
    le_end = stroff_new + len(strtab)

    # Rebuild LC_SEGMENT_64 commands (3) + LC_SYMTAB + LC_DYSYMTAB + LC_UUID = 6 LCs.
    seg_cmds = bytearray()
    final_segs = groups + [dict(name='__LINKEDIT', vmaddr=le_vm, vmsize=align_up(le_end - le_fo, 0x1000),
                                fileoff=le_fo, filesize=le_end - le_fo, maxprot=1, initprot=1,
                                flags=0, sections=[])]
    for g in final_segs:
        sc = bytearray(72 + 80 * len(g['sections']))
        struct.pack_into('<II', sc, 0, LC_SEGMENT_64, len(sc))
        sc[8:8 + len(g['name'])] = g['name'].encode()
        struct.pack_into('<QQQQiiII', sc, 24, g['vmaddr'], g['vmsize'], g['fileoff'], g['filesize'],
                         g['maxprot'], g['initprot'], len(g['sections']), g['flags'])
        so = 72
        for s in g['sections']:
            sbuf = bytearray(out_bytes[s['raw_off']:s['raw_off'] + 80])
            # clear section reloff/nreloc, set segname to this group name
            struct.pack_into('<II', sbuf, 56, 0, 0)
            sbuf[16:32] = b'\0' * 16
            gname_b = g['name'].encode()
            sbuf[16:16 + len(gname_b)] = gname_b
            sc[so:so + 80] = sbuf
            so += 80
        seg_cmds += sc

    # Deterministic zero LC_UUID so identical source + flags produce byte-identical kext binaries
    uuid_raw = struct.pack('<II', LC_UUID, 24) + b'\0' * 16
    sym_cmd = struct.pack('<IIIIII', LC_SYMTAB, 24, symoff_new, len(ordered_syms), stroff_new, len(strtab))
    # 20 uint32 LC_DYSYMTAB fields (indices in macho_common order):
    dsym_vals = [
        LC_DYSYMTAB, 80,
        0, 0,                  # ilocalsym, nlocalsym (0 like official)
        0, nextdefsym,         # iextdefsym, nextdefsym
        iundefsym, nundefsym,  # iundefsym, nundefsym
        0, 0,                  # tocoff, ntoc
        0, 0,                  # modtaboff, nmodtab
        0, 0,                  # extrefsymoff, nextrefsyms
        0, 0,                  # indirectsymoff, nindirectsyms
        extreloff_new, len(ext_recs),  # extreloff, nextrel
        loc_off_in_le, len(loc_recs),  # locreloff, nlocrel
    ]
    dsym_cmd = struct.pack('<20I', *dsym_vals)

    lc_blob = seg_cmds + sym_cmd + dsym_cmd + uuid_raw
    sizeofcmds = len(lc_blob)
    hdr_end = 32 + sizeofcmds

    # Write tables at their offsets (extend buffer first)
    out.extend(b'\0' * (le_end - len(out)))
    out[loc_off_in_le:loc_off_in_le + len(loc_blob)] = loc_blob
    out[symoff_new:symoff_new + len(sym_blob)] = sym_blob
    out[extreloff_new:extreloff_new + len(ext_blob)] = ext_blob
    out[stroff_new:stroff_new + len(strtab)] = strtab

    # Mach header: magic(0), cputype(4), cpusubtype(8), filetype(12)=0xb, ncmds(16)=6, sizeofcmds(20), flags(24)=0x85, reserved(28)=0
    struct.pack_into('<I', out, 12, 0xb)
    struct.pack_into('<I', out, 16, 6)
    struct.pack_into('<I', out, 20, sizeofcmds)
    struct.pack_into('<I', out, 24, 0x85)
    struct.pack_into('<I', out, 28, 0)
    out[32:32 + sizeofcmds] = lc_blob
    first_sec_data = min(s['offset'] for s in groups[0]['sections'] if s['offset'] != 0) if groups[0]['name'] != '__TEXT' else min(s['offset'] for g in groups for s in g['sections'] if s['offset'] != 0)
    assert hdr_end <= first_sec_data, f'LCs end {hdr_end:#x} > first section data {first_sec_data:#x}'
    for z in range(hdr_end, first_sec_data):
        out[z] = 0

    Path(out_path).parent.mkdir(parents=True, exist_ok=True)
    open(out_path, 'wb').write(out)
    print(f'OK -> {out_path}: {len(out)}B, nlist={len(ordered_syms)} (def={nextdefsym}, undef={nundefsym}), '
          f'local={len(loc_recs)}, ext_data={len(ext_data_recs)}, ext_branch={len(ext_br_recs)}, skipped_local={skipped_local}')


if __name__ == '__main__':
    convert(sys.argv[1], sys.argv[2])

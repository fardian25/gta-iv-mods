# Merakit StreamingPetaArena.asi (DLL 32-bit kecil) tanpa compiler.
# Isinya hanya DllMain: kalau GTAIV.exe = 1.2.0.59 (cap waktu PE 0x63D3E735) dan kode di RVA 0x10D6 masih asli
# (mov edi, 0x28000 = arena streaming 160 MB), angkanya diganti menjadi ARENA_MB. Selain itu tidak melakukan apa-apa.
# Pakai: python buat_asi.py <file keluaran>
import struct, sys
ARENA_MB = 256
p32 = lambda v: struct.pack('<I', v & 0xffffffff)

TEXT, IDATA, RELOC = 0x1000, 0x2000, 0x3000
# --- import kernel32: GetModuleHandleA, VirtualProtect
names = [b'GetModuleHandleA', b'VirtualProtect']
idt = 40; ilt = idt; iat = ilt + 12; pos = iat + 12
hint = []; blob = b''
for n in names:
    hint.append(IDATA + pos + len(blob)); e = b'\0\0' + n + b'\0'; blob += e + b'\0' * (len(e) % 2)
dll = IDATA + pos + len(blob); blob += b'kernel32.dll\0'
thunk = b''.join(p32(h) for h in hint) + p32(0)
idata = p32(IDATA + ilt) + p32(0) + p32(0) + p32(dll) + p32(IDATA + iat) + b'\0' * 20 + thunk + thunk + blob
GMH, VP = IDATA + iat, IDATA + iat + 4

# --- kode
code = bytearray(); fix = []; lab = {}
def e(h): code.extend(bytes.fromhex(h))
def j(op, l): code.append(op); fix.append((len(code), l)); code.append(0)
e('53 56'); e('83 7C 24 10 01'); j(0x75, 'done')                         # push ebx, esi; reason == DLL_PROCESS_ATTACH?
e('8B 5C 24 0C'); e('6A 00'); e('FF 93'); code += p32(GMH)               # ebx = alamat DLL ini; GetModuleHandleA(0)
e('85 C0'); j(0x74, 'done')
e('8B 48 3C'); e('81 7C 08 08'); code += p32(0x63D3E735); j(0x75, 'done') # cap waktu PE game
e('8D B0'); code += p32(0x10D6)                                          # esi = kode yang diubah
e('81 3E BF 00 80 02'); j(0x75, 'done')
e('81 7E 04 00 85 F6 77'); j(0x75, 'done')
e('81 7E 08 0F 72 08 81'); j(0x75, 'done')
e('6A 00 54 6A 40 6A 05 56 FF 93'); code += p32(VP)                      # VirtualProtect(esi, 5, RWX, &lama)
e('85 C0'); j(0x74, 'pop')
e('C7 46 01'); code += p32(ARENA_MB * 1024)                              # mov edi, ARENA_MB * 1024
e('8B 04 24 54 50 6A 05 56 FF 93'); code += p32(VP)                      # proteksi semula
lab['pop'] = len(code); e('59')
lab['done'] = len(code); e('B8 01 00 00 00 5E 5B C2 0C 00')              # return TRUE
for at, l in fix: code[at] = lab[l] - at - 1
reloc = p32(TEXT) + p32(12) + b'\0\0\0\0'                                # tabel relokasi kosong: boleh dimuat di alamat mana pun

secs = [(b'.text', TEXT, bytes(code), 0x60000020), (b'.idata', IDATA, idata, 0xC0000040), (b'.reloc', RELOC, reloc, 0x42000040)]
H = 0x200; al = lambda v, a: (v + a - 1) // a * a
dirs = [(0, 0)] * 16; dirs[1] = (IDATA, 40); dirs[5] = (RELOC, 12); dirs[12] = (IDATA + iat, 12)
opt = struct.pack('<HBBIIIIII', 0x10B, 14, 0, H, H * 2, 0, TEXT, TEXT, IDATA)
opt += struct.pack('<IIIHHHHHHIIIIHHIIIIII', 0x10000000, 0x1000, H, 6, 0, 1, 0, 6, 0, 0, 0x4000, H, 0, 2, 0x140, 0x100000, 0x1000, 0x100000, 0x1000, 0, 16)
opt += b''.join(struct.pack('<II', *d) for d in dirs)
pe = b'PE\0\0' + struct.pack('<HHIIIHH', 0x14C, len(secs), 0, 0, 0, len(opt), 0x2102) + opt
raw = H; body = b''
for n, va, data, ch in secs:
    size = al(len(data), H); pe += struct.pack('<8sIIIIIIHHI', n, len(data), va, size, raw, 0, 0, 0, 0, ch); raw += size; body += data.ljust(size, b'\0')
out = (b'MZ' + b'\0' * 58 + p32(0x80)).ljust(0x80, b'\0') + pe
open(sys.argv[1], 'wb').write(out.ljust(H, b'\0') + body); print('ok', len(code), 'byte kode, arena', ARENA_MB, 'MB')

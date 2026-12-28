"""
External memory reader for Mewgenics.
Attaches via ReadProcessMemory — no DLL injection needed.
Can scan for patterns, read known struct offsets, monitor changes.
"""
import ctypes
import ctypes.wintypes
import struct
import sys
import time

kernel32 = ctypes.windll.kernel32

PROCESS_VM_READ = 0x0010
PROCESS_QUERY_INFORMATION = 0x0400

# SDK-confirmed Character struct offsets
CHAR_NAME = 656       # glaiel::wstring (UTF-16)
CHAR_IS_PLAYER = 1161 # byte
CHAR_HP = 1200        # int32
CHAR_BARRIER_HP = 1204
CHAR_LIVES = 1208
CHAR_MAX_HP = 1212    # int32
CHAR_IS_DEAD = 1218   # byte
CHAR_STR = 1440
CHAR_DEX = 1444
CHAR_CON = 1448
CHAR_INT = 1452
CHAR_SPD = 1456
CHAR_CHA = 1460
CHAR_LCK = 1464
CHAR_TYPE = 3316      # 0=Enemy, 3=Cat, 4=Object


def find_process(name="Mewgenics.exe"):
    """Find PID of a process by name."""
    import subprocess
    result = subprocess.run(["tasklist", "/FI", f"IMAGENAME eq {name}", "/FO", "CSV", "/NH"],
                          capture_output=True, text=True)
    for line in result.stdout.strip().split('\n'):
        if name.lower() in line.lower():
            parts = line.strip('"').split('","')
            if len(parts) >= 2:
                return int(parts[1])
    return None


def open_process(pid):
    """Open process handle for reading."""
    handle = kernel32.OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, False, pid)
    if not handle:
        raise OSError(f"OpenProcess failed for PID {pid}: {ctypes.GetLastError()}")
    return handle


def read_mem(handle, address, size):
    """Read bytes from process memory."""
    buf = ctypes.create_string_buffer(size)
    bytes_read = ctypes.c_size_t()
    ok = kernel32.ReadProcessMemory(handle, ctypes.c_void_p(address), buf, size, ctypes.byref(bytes_read))
    if not ok:
        return None
    return buf.raw[:bytes_read.value]


def read_int32(handle, address):
    data = read_mem(handle, address, 4)
    return struct.unpack('<i', data)[0] if data and len(data) == 4 else None


def read_byte(handle, address):
    data = read_mem(handle, address, 1)
    return data[0] if data and len(data) == 1 else None


def read_wstring(handle, address):
    """Read a glaiel::wstring (UTF-16, SSO or heap-allocated)."""
    data = read_mem(handle, address, 32)
    if not data or len(data) < 32:
        return ""
    length = struct.unpack('<Q', data[16:24])[0]
    capacity = struct.unpack('<Q', data[24:32])[0]
    if length <= 0 or length > 200:
        return ""
    if capacity <= 7:  # SSO inline
        char_data = data[:length * 2]
    else:  # heap allocated
        ptr = struct.unpack('<Q', data[0:8])[0]
        char_data = read_mem(handle, ptr, length * 2)
        if not char_data:
            return ""
    try:
        return char_data.decode('utf-16-le')
    except:
        return ""


def read_fighter(handle, char_base):
    """Read a Character struct at the given address."""
    name = read_wstring(handle, char_base + CHAR_NAME)
    hp = read_int32(handle, char_base + CHAR_HP)
    max_hp = read_int32(handle, char_base + CHAR_MAX_HP)
    barrier = read_int32(handle, char_base + CHAR_BARRIER_HP)
    lives = read_int32(handle, char_base + CHAR_LIVES)
    is_dead = read_byte(handle, char_base + CHAR_IS_DEAD)
    is_player = read_byte(handle, char_base + CHAR_IS_PLAYER)
    char_type = read_int32(handle, char_base + CHAR_TYPE)
    stats = {}
    for stat_name, offset in [('STR', CHAR_STR), ('DEX', CHAR_DEX), ('CON', CHAR_CON),
                               ('INT', CHAR_INT), ('SPD', CHAR_SPD), ('CHA', CHAR_CHA), ('LCK', CHAR_LCK)]:
        stats[stat_name] = read_int32(handle, char_base + offset)

    return {
        'name': name, 'hp': hp, 'max_hp': max_hp, 'barrier': barrier,
        'lives': lives, 'is_dead': is_dead, 'is_player': is_player,
        'type': char_type, 'stats': stats, 'address': char_base
    }


def scan_for_stat_pattern(handle, stats_tuple):
    """Scan process memory for a specific stat pattern (7 int32s)."""
    pattern = b''
    for s in stats_tuple:
        pattern += struct.pack('<i', s)

    MEM_COMMIT = 0x1000
    PAGE_READABLE = 0xEE

    class MEMORY_BASIC_INFORMATION(ctypes.Structure):
        _fields_ = [
            ("BaseAddress", ctypes.c_void_p),
            ("AllocationBase", ctypes.c_void_p),
            ("AllocationProtect", ctypes.wintypes.DWORD),
            ("PartitionId", ctypes.wintypes.WORD),
            ("RegionSize", ctypes.c_size_t),
            ("State", ctypes.wintypes.DWORD),
            ("Protect", ctypes.wintypes.DWORD),
            ("Type", ctypes.wintypes.DWORD),
        ]

    addr = 0x10000
    hits = []
    while addr < 0x7FFFFFFEFFFF:
        mbi = MEMORY_BASIC_INFORMATION()
        result = kernel32.VirtualQueryEx(handle, ctypes.c_void_p(addr), ctypes.byref(mbi), ctypes.sizeof(mbi))
        if result == 0:
            break

        if mbi.State == MEM_COMMIT and (mbi.Protect & PAGE_READABLE) and not (mbi.Protect & 0x100):
            region_size = min(mbi.RegionSize, 5_000_000)
            data = read_mem(handle, mbi.BaseAddress, region_size)
            if data:
                pos = 0
                while True:
                    idx = data.find(pattern, pos)
                    if idx == -1:
                        break
                    if idx % 4 == 0:  # int32-aligned
                        stats_addr = mbi.BaseAddress + idx
                        char_base = stats_addr - 1440
                        hits.append(char_base)
                    pos = idx + 4

        addr = mbi.BaseAddress + mbi.RegionSize
        if addr <= mbi.BaseAddress:
            break

    return hits


def scan_nearby(handle, known_addr, stride=0xEE0, count=20):
    """Scan nearby addresses for more Character structs."""
    fighters = []
    for i in range(-count, count + 1):
        check = known_addr + i * stride
        if check == known_addr:
            continue
        data = read_mem(handle, check + CHAR_HP, 16)
        if not data:
            continue
        hp = struct.unpack('<i', data[0:4])[0]
        max_hp = struct.unpack('<i', data[12:16])[0]
        if max_hp <= 0 or max_hp > 9999 or hp < 0 or hp > max_hp + 100:
            continue
        type_data = read_mem(handle, check + CHAR_TYPE, 4)
        if not type_data:
            continue
        char_type = struct.unpack('<i', type_data)[0]
        if char_type < 0 or char_type > 4:
            continue
        name = read_wstring(handle, check + CHAR_NAME)
        if len(name) < 1 or len(name) > 50:
            continue
        fighters.append(read_fighter(handle, check))
    return fighters


def main():
    pid = find_process()
    if not pid:
        print("Mewgenics not running")
        return

    print(f"Attached to Mewgenics PID {pid}")
    handle = open_process(pid)

    mode = sys.argv[1] if len(sys.argv) > 1 else "scan"

    if mode == "scan":
        # Scan for known cat stat patterns
        patterns = {
            "Isabella": (6, 2, 9, 5, 5, 4, 6),
            "Maneo": (5, 4, 5, 4, 7, 3, 4),
            "Agni": (5, 4, 4, 7, 3, 7, 6),
            "Amogus": (6, 7, 3, 5, 4, 5, 7),
        }

        all_addrs = []
        for name, stats in patterns.items():
            print(f"Scanning for {name}...", end=" ", flush=True)
            hits = scan_for_stat_pattern(handle, stats)
            for addr in hits:
                fighter = read_fighter(handle, addr)
                if fighter and fighter['max_hp'] and 0 < fighter['max_hp'] < 9999:
                    print(f"FOUND at 0x{addr:X} HP={fighter['hp']}/{fighter['max_hp']}")
                    all_addrs.append(addr)
                    break
            else:
                print("not found")

        if all_addrs:
            # Scan nearby for enemies
            print("\nScanning for nearby fighters (enemies)...")
            nearby = scan_nearby(handle, all_addrs[0])
            for f in nearby:
                type_str = {0: "Enemy", 1: "Small", 2: "Boss", 3: "Cat", 4: "Object"}.get(f['type'], f'T{f["type"]}')
                player = " [PLAYER]" if f['is_player'] else ""
                dead = " [DEAD]" if f['is_dead'] else ""
                print(f"  [{type_str}] {f['name']} HP:{f['hp']}/{f['max_hp']}{player}{dead}")

    elif mode == "monitor":
        # Monitor known addresses (pass hex addresses as args)
        addrs = [int(a, 16) for a in sys.argv[2:]]
        if not addrs:
            print("Usage: memreader.py monitor 0xADDR1 0xADDR2 ...")
            return

        print(f"Monitoring {len(addrs)} fighters...")
        while True:
            for addr in addrs:
                f = read_fighter(handle, addr)
                if f:
                    print(f"  {f['name']:12s} HP:{f['hp']:3d}/{f['max_hp']:3d}", end="")
            print(f"  [{time.strftime('%H:%M:%S')}]")
            time.sleep(2)

    elif mode == "screenshot":
        # Take a screenshot of the game window
        try:
            import pyautogui
            img = pyautogui.screenshot()
            path = "game_screenshot.png"
            img.save(path)
            print(f"Screenshot saved to {path}")
        except ImportError:
            print("pip install pyautogui for screenshots")

    kernel32.CloseHandle(handle)


if __name__ == "__main__":
    main()

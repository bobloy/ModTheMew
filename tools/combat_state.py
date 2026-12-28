"""
Combat state reader — reads game memory + takes screenshot.
Run this to get a full snapshot of the current combat state.
Usage: python combat_state.py [--monitor] [--no-screenshot]
"""
import ctypes
import ctypes.wintypes
import struct
import sys
import time
import os

kernel32 = ctypes.windll.kernel32
PROCESS_VM_READ = 0x0010
PROCESS_QUERY_INFORMATION = 0x0400

# SDK-confirmed Character struct offsets
OFFSETS = {
    'NAME': 656, 'IS_PLAYER': 1161, 'HP': 1200, 'BARRIER_HP': 1204,
    'LIVES': 1208, 'MAX_HP': 1212, 'IS_DEAD': 1218,
    'STR': 1440, 'DEX': 1444, 'CON': 1448, 'INT': 1452,
    'SPD': 1456, 'CHA': 1460, 'LCK': 1464,
    'BUFFED_STR': 1776, 'BUFFED_DEX': 1780, 'BUFFED_CON': 1784,
    'BUFFED_INT': 1788, 'BUFFED_SPD': 1792,
    'IS_STATIC': 3290, 'IS_INANIMATE': 3291,
    'IS_CHAMPION': 3294, 'IS_ELITE': 3295, 'TYPE': 3316,
}
STRIDE = 0xEE0  # Character struct size


def find_pid(name="Mewgenics.exe"):
    import subprocess
    r = subprocess.run(["tasklist", "/FI", f"IMAGENAME eq {name}", "/FO", "CSV", "/NH"],
                      capture_output=True, text=True)
    for line in r.stdout.strip().split('\n'):
        if name.lower() in line.lower():
            parts = line.strip('"').split('","')
            if len(parts) >= 2:
                return int(parts[1])
    return None


def open_proc(pid):
    h = kernel32.OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, False, pid)
    if not h: raise OSError(f"OpenProcess failed: {ctypes.GetLastError()}")
    return h


def read(h, addr, size):
    buf = ctypes.create_string_buffer(size)
    n = ctypes.c_size_t()
    if not kernel32.ReadProcessMemory(h, ctypes.c_void_p(addr), buf, size, ctypes.byref(n)):
        return None
    return buf.raw[:n.value]


def read_i32(h, addr):
    d = read(h, addr, 4)
    return struct.unpack('<i', d)[0] if d and len(d) == 4 else None


def read_u8(h, addr):
    d = read(h, addr, 1)
    return d[0] if d else None


def read_wstr(h, addr):
    d = read(h, addr, 32)
    if not d or len(d) < 32: return ""
    length = struct.unpack('<Q', d[16:24])[0]
    cap = struct.unpack('<Q', d[24:32])[0]
    if length <= 0 or length > 200: return ""
    if cap <= 7:
        cd = d[:length * 2]
    else:
        ptr = struct.unpack('<Q', d[0:8])[0]
        cd = read(h, ptr, length * 2)
        if not cd: return ""
    try: return cd.decode('utf-16-le')
    except: return ""


def read_fighter(h, base):
    name = read_wstr(h, base + OFFSETS['NAME'])
    hp = read_i32(h, base + OFFSETS['HP'])
    max_hp = read_i32(h, base + OFFSETS['MAX_HP'])
    if max_hp is None or max_hp <= 0 or max_hp > 9999: return None
    if hp is None or hp < 0: return None

    return {
        'addr': base, 'name': name,
        'hp': hp, 'max_hp': max_hp,
        'barrier': read_i32(h, base + OFFSETS['BARRIER_HP']) or 0,
        'lives': read_i32(h, base + OFFSETS['LIVES']) or 0,
        'dead': bool(read_u8(h, base + OFFSETS['IS_DEAD'])),
        'player': bool(read_u8(h, base + OFFSETS['IS_PLAYER'])),
        'type': read_i32(h, base + OFFSETS['TYPE']) or 0,
        'static': bool(read_u8(h, base + OFFSETS['IS_STATIC'])),
        'str': read_i32(h, base + OFFSETS['STR']),
        'dex': read_i32(h, base + OFFSETS['DEX']),
        'con': read_i32(h, base + OFFSETS['CON']),
        'int': read_i32(h, base + OFFSETS['INT']),
        'spd': read_i32(h, base + OFFSETS['SPD']),
        'cha': read_i32(h, base + OFFSETS['CHA']),
        'lck': read_i32(h, base + OFFSETS['LCK']),
        'champion': bool(read_u8(h, base + OFFSETS['IS_CHAMPION'])),
        'elite': bool(read_u8(h, base + OFFSETS['IS_ELITE'])),
    }


def scan_pattern(h, pattern_bytes):
    """Scan heap for a byte pattern."""
    class MBI(ctypes.Structure):
        _fields_ = [("BaseAddress", ctypes.c_void_p), ("AllocationBase", ctypes.c_void_p),
                     ("AllocationProtect", ctypes.wintypes.DWORD), ("PartitionId", ctypes.wintypes.WORD),
                     ("RegionSize", ctypes.c_size_t), ("State", ctypes.wintypes.DWORD),
                     ("Protect", ctypes.wintypes.DWORD), ("Type", ctypes.wintypes.DWORD)]

    addr = 0x10000
    hits = []
    while addr < 0x7FFFFFFEFFFF:
        mbi = MBI()
        if kernel32.VirtualQueryEx(h, ctypes.c_void_p(addr), ctypes.byref(mbi), ctypes.sizeof(mbi)) == 0:
            break
        if mbi.State == 0x1000 and (mbi.Protect & 0xEE) and not (mbi.Protect & 0x100):
            data = read(h, mbi.BaseAddress, min(mbi.RegionSize, 5_000_000))
            if data:
                pos = 0
                while True:
                    idx = data.find(pattern_bytes, pos)
                    if idx == -1: break
                    if idx % 4 == 0:
                        hits.append(mbi.BaseAddress + idx)
                    pos = idx + 4
        addr = mbi.BaseAddress + mbi.RegionSize
        if addr <= mbi.BaseAddress: break
    return hits


def find_fighters_by_stats(h, known_stats):
    """Find Character structs by known stat patterns, then scan nearby for all fighters."""
    found_bases = []

    for name, stats in known_stats.items():
        pattern = b''.join(struct.pack('<i', s) for s in stats)
        hits = scan_pattern(h, pattern)
        for stats_addr in hits:
            base = stats_addr - 1440
            f = read_fighter(h, base)
            if f and f['max_hp'] > 0 and f['max_hp'] < 9999:
                found_bases.append(base)
                break

    if not found_bases:
        return []

    # Scan nearby for all fighters (including enemies)
    anchor = found_bases[0]
    all_fighters = []
    seen = set()

    for i in range(-20, 21):
        check = anchor + i * STRIDE
        f = read_fighter(h, check)
        if f and f['name'] and check not in seen:
            seen.add(check)
            all_fighters.append(f)

    return all_fighters


def take_screenshot():
    """Take a screenshot of the game window."""
    try:
        import pyautogui
        import pygetwindow as gw
        wins = gw.getWindowsWithTitle('Mewgenics')
        if not wins:
            wins = [w for w in gw.getAllWindows() if 'mew' in w.title.lower()]
        if wins:
            win = wins[0]
            img = pyautogui.screenshot(region=(win.left, win.top, win.width, win.height))
            path = os.path.join(os.path.dirname(__file__), 'game_screenshot.png')
            img.save(path)
            return path
    except Exception as e:
        print(f"Screenshot failed: {e}")
    return None


TYPE_NAMES = {0: "Enemy", 1: "Small", 2: "Boss", 3: "Cat", 4: "Object"}


def print_fighters(fighters, show_objects=False):
    """Pretty-print fighter list."""
    cats = [f for f in fighters if f['type'] == 3 and f['player']]
    enemies = [f for f in fighters if f['type'] in (0, 1, 2) or (not f['player'] and f['type'] == 3 and not f['static'])]
    objects = [f for f in fighters if f['type'] == 4 and not f['static']]

    print("\n=== PLAYER CATS ===")
    for f in cats:
        dead = " [DEAD]" if f['dead'] else ""
        stats = f"STR:{f['str']} DEX:{f['dex']} CON:{f['con']} INT:{f['int']} SPD:{f['spd']} CHA:{f['cha']} LCK:{f['lck']}"
        print(f"  {f['name']:15s} HP:{f['hp']:3d}/{f['max_hp']:3d}{dead}  {stats}")

    print("\n=== ENEMIES ===")
    for f in enemies:
        dead = " [DEAD]" if f['dead'] else ""
        t = TYPE_NAMES.get(f['type'], f'T{f["type"]}')
        champ = " [CHAMPION]" if f['champion'] else ""
        elite = " [ELITE]" if f['elite'] else ""
        print(f"  {f['name']:15s} HP:{f['hp']:3d}/{f['max_hp']:3d} ({t}){dead}{champ}{elite}")

    if show_objects and objects:
        print("\n=== OBJECTS ===")
        for f in objects:
            print(f"  {f['name']:15s} HP:{f['hp']:3d}/{f['max_hp']:3d}")


def main():
    pid = find_pid()
    if not pid:
        print("Mewgenics not running")
        return

    h = open_proc(pid)
    print(f"Attached to Mewgenics PID {pid}")

    # Known cat stats (update these for your current cats)
    known = {
        "Isabella": (6, 2, 9, 5, 5, 4, 6),
        "Maneo": (5, 4, 5, 4, 7, 3, 4),
        "Agni": (5, 4, 4, 7, 3, 7, 6),
        "Amogus": (6, 7, 3, 5, 4, 5, 7),
    }

    monitor = "--monitor" in sys.argv
    no_ss = "--no-screenshot" in sys.argv

    print("Scanning for fighters...")
    fighters = find_fighters_by_stats(h, known)

    if not fighters:
        print("No fighters found. Are you in combat?")
        kernel32.CloseHandle(h)
        return

    print_fighters(fighters)

    if not no_ss:
        path = take_screenshot()
        if path:
            print(f"\nScreenshot: {path}")

    if monitor:
        # Cache addresses of real combatants
        combatants = [f for f in fighters if not f['static'] and f['type'] != 4]
        addrs = [(f['name'], f['addr']) for f in combatants]

        print(f"\nMonitoring {len(addrs)} combatants (Ctrl+C to stop)...")
        try:
            while True:
                time.sleep(3)
                line = time.strftime('%H:%M:%S') + " | "
                for name, addr in addrs:
                    f = read_fighter(h, addr)
                    if f:
                        dead = "X" if f['dead'] else " "
                        line += f"{name}:{f['hp']}/{f['max_hp']}{dead} "
                print(line)
        except KeyboardInterrupt:
            print("\nStopped.")

    kernel32.CloseHandle(h)


if __name__ == "__main__":
    main()

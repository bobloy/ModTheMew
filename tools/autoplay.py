"""
Mewgenics game automation — launch campaign, enter combat, read state.
Uses pyautogui for mouse clicks and PostMessage for keyboard input.
"""
import pyautogui
import pygetwindow as gw
import ctypes
import ctypes.wintypes
import time
import subprocess
import sys
import os

# Game paths (override with MEWGENICS_DIR env var)
def _find_game_dir():
    env = os.environ.get("MEWGENICS_DIR")
    if env and os.path.isdir(env):
        return env
    for cand in (
        r"C:\Program Files (x86)\Steam\steamapps\common\Mewgenics",
        r"C:\Program Files\Steam\steamapps\common\Mewgenics",
        r"D:\SteamLibrary\steamapps\common\Mewgenics",
    ):
        if os.path.isfile(os.path.join(cand, "Mewgenics.exe")):
            return cand
    return r"C:\Program Files (x86)\Steam\steamapps\common\Mewgenics"

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
GAME_DIR = _find_game_dir()
GAME_EXE = os.path.join(GAME_DIR, "Mewgenics.exe")
MOD_SRC = os.path.join(REPO_ROOT, "src")
MOD_DLL = os.path.join(MOD_SRC, r"bin\Release\net8.0\win-x64\publish\ModTheMew.dll")
BOOT_DLL = os.path.join(MOD_SRC, r"boot\ModTheMewBoot.dll")
MOD_DEST = os.path.join(GAME_DIR, r"mods\ModTheMew.dll")
BOOT_DEST = os.path.join(GAME_DIR, r"mods\ModTheMewBoot.dll")
LOG_FILE = os.path.join(GAME_DIR, "modthemew.log")

# Click positions as (x%, y%) of window
CLICKS = {
    "campaign_file_1": (0.12, 0.22),  # Debug menu: Campaign File 1
    "combat_debug": (0.85, 0.35),     # Debug menu: Combat Debug
    "first_skull": (0.35, 0.52),      # Map: first skull (combat encounter)
    "end_turn": (0.92, 0.88),         # Combat: End Turn button (bottom-right)
}


def find_window():
    """Find the Mewgenics game window."""
    wins = gw.getWindowsWithTitle('Mewgenics')
    if not wins:
        wins = [w for w in gw.getAllWindows() if 'mew' in w.title.lower()]
    return wins[0] if wins else None


def click_game(name_or_pct, delay=1.0):
    """Click a position in the game window. Takes a CLICKS key or (x%, y%) tuple."""
    w = find_window()
    if not w:
        print("Game window not found")
        return False

    try:
        w.activate()
    except Exception:
        pass  # Window already active or permission issue
    time.sleep(0.3)

    if isinstance(name_or_pct, str):
        pct = CLICKS[name_or_pct]
    else:
        pct = name_or_pct

    x = w.left + int(w.width * pct[0])
    y = w.top + int(w.height * pct[1])
    print(f"  Click '{name_or_pct}' at ({x}, {y})")
    pyautogui.click(x, y)
    time.sleep(delay)
    return True


def screenshot(filename="game_screenshot.png"):
    """Take a screenshot of the game window."""
    w = find_window()
    if not w:
        return None
    path = os.path.join(os.path.dirname(__file__), filename)
    img = pyautogui.screenshot(region=(w.left, w.top, w.width, w.height))
    img.save(path)
    return path


def is_game_running():
    """Check if Mewgenics.exe is running."""
    r = subprocess.run(["tasklist", "/FI", "IMAGENAME eq Mewgenics.exe", "/FO", "CSV", "/NH"],
                      capture_output=True, text=True)
    return "mewgenics" in r.stdout.lower()


def kill_game():
    """Kill the game process."""
    subprocess.run(["taskkill", "/F", "/IM", "Mewgenics.exe"],
                  capture_output=True)
    time.sleep(2)


def launch_game():
    """Launch the game from its directory."""
    subprocess.Popen(["cmd", "/c", "start", "Mewgenics.exe"],
                    cwd=GAME_DIR, shell=True)
    print("Game launching...")
    time.sleep(8)  # Wait for game to start


def deploy_mod():
    """Copy the latest mod DLL and Mewjector boot shim to the game directory."""
    import shutil
    os.makedirs(os.path.dirname(MOD_DEST), exist_ok=True)
    if os.path.exists(MOD_DLL):
        shutil.copy2(MOD_DLL, MOD_DEST)
        print(f"Deployed {MOD_DLL} -> {MOD_DEST}")
    else:
        print(f"WARNING: {MOD_DLL} not found")
    if os.path.exists(BOOT_DLL):
        shutil.copy2(BOOT_DLL, BOOT_DEST)
        print(f"Deployed {BOOT_DLL} -> {BOOT_DEST}")
    else:
        print(f"WARNING: {BOOT_DLL} not found")


def clear_log():
    """Clear the mod log file."""
    try:
        os.remove(LOG_FILE)
    except FileNotFoundError:
        pass


def read_log():
    """Read the mod log file."""
    try:
        with open(LOG_FILE, 'r', errors='replace') as f:
            return f.read()
    except FileNotFoundError:
        return ""


def wait_for_log(pattern, timeout=30):
    """Wait for a pattern to appear in the log."""
    start = time.time()
    while time.time() - start < timeout:
        log = read_log()
        if pattern in log:
            return True
        time.sleep(1)
    return False


# ── High-level automation sequences ──────────────────────────────

def full_restart_to_combat():
    """Full sequence: kill game → deploy → launch → load campaign → enter combat."""
    print("=== Full restart to combat ===")

    kill_game()
    deploy_mod()
    clear_log()
    launch_game()

    # Wait for game window
    for _ in range(10):
        if find_window():
            break
        time.sleep(1)

    if not find_window():
        print("FAILED: Game window not found")
        return False

    time.sleep(2)
    screenshot("01_main_menu.png")

    # Click Campaign File 1
    print("Clicking Campaign File 1...")
    click_game("campaign_file_1", delay=8)
    screenshot("02_map.png")

    # Wait for save to load
    print("Waiting for save load...")
    wait_for_log("campaign01.sav", timeout=15)

    # Click first skull for combat
    print("Clicking first skull...")
    click_game("first_skull", delay=5)
    screenshot("03_combat.png")

    # Wait for level loader
    if wait_for_log("LEVEL LOADER", timeout=10):
        print("Combat loaded!")
    else:
        print("WARNING: Level loader didn't fire")

    # Wait for combat scan
    print("Waiting for fighter scan...")
    if wait_for_log("[StatScan]", timeout=20):
        print("Fighters scanned!")
    else:
        print("WARNING: Stat scan didn't complete")

    screenshot("04_combat_ready.png")
    print("=== Ready for testing ===")
    return True


def quick_combat():
    """Assumes game is at main menu — just load campaign and enter combat."""
    print("=== Quick combat entry ===")

    click_game("campaign_file_1", delay=8)
    wait_for_log("campaign01.sav", timeout=15)
    click_game("first_skull", delay=5)
    wait_for_log("LEVEL LOADER", timeout=10)
    print("In combat!")
    return True


if __name__ == "__main__":
    cmd = sys.argv[1] if len(sys.argv) > 1 else "full"

    if cmd == "full":
        full_restart_to_combat()
    elif cmd == "quick":
        quick_combat()
    elif cmd == "screenshot":
        path = screenshot()
        print(f"Screenshot: {path}")
    elif cmd == "click":
        name = sys.argv[2]
        click_game(name)
    elif cmd == "deploy":
        kill_game()
        deploy_mod()
        clear_log()
        launch_game()
    else:
        print(f"Usage: autoplay.py [full|quick|screenshot|click <name>|deploy]")

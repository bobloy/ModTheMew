#!/usr/bin/env python3
"""
GPAK Extractor/Packer for Mewgenics & The End Is Nigh
Based on ShootMe/GPAK-Extractor

Usage:
  python gpak_tool.py extract <file.gpak> [output_dir]
  python gpak_tool.py pack <input_dir> [output.gpak]
  python gpak_tool.py list <file.gpak>
"""

import struct
import sys
import os

def read_int(f):
    return struct.unpack('<i', f.read(4))[0]

def read_short(f):
    return struct.unpack('<h', f.read(2))[0]

def read_text(f, length):
    return f.read(length).decode('utf-8')

def write_int(f, value):
    f.write(struct.pack('<i', value))

def write_short(f, value):
    f.write(struct.pack('<h', value))

def write_text(f, value):
    f.write(value.replace('\\', '/').encode('utf-8'))


def list_gpak(gpak_path):
    """List all files in a .gpak archive."""
    with open(gpak_path, 'rb') as f:
        count = read_int(f)
        entries = []
        for _ in range(count):
            text_len = read_short(f)
            path = read_text(f, text_len)
            length = read_int(f)
            entries.append((path, length))

        print(f"Archive: {gpak_path}")
        print(f"Total files: {count}")
        print(f"{'Size':>12}  Path")
        print("-" * 60)
        total_size = 0
        for path, length in entries:
            print(f"{length:>12,}  {path}")
            total_size += length
        print("-" * 60)
        print(f"{total_size:>12,}  TOTAL")


def extract_gpak(gpak_path, output_dir=None):
    """Extract all files from a .gpak archive."""
    if output_dir is None:
        output_dir = os.path.join(os.path.dirname(gpak_path), "Output")

    with open(gpak_path, 'rb') as f:
        count = read_int(f)
        entries = []
        for _ in range(count):
            text_len = read_short(f)
            path = read_text(f, text_len)
            length = read_int(f)
            entries.append({'path': path, 'length': length, 'offset': 0})

        data_start = f.tell()
        offset = data_start
        for entry in entries:
            entry['offset'] = offset
            offset += entry['length']

        print(f"Extracting {count} files to {output_dir}...")
        for i, entry in enumerate(entries):
            out_path = os.path.join(output_dir, entry['path'])
            os.makedirs(os.path.dirname(out_path), exist_ok=True)

            f.seek(entry['offset'])
            data = f.read(entry['length'])

            with open(out_path, 'wb') as out:
                out.write(data)

            if (i + 1) % 500 == 0 or i == count - 1:
                print(f"  [{i+1}/{count}] {entry['path']}")

    print(f"Done! Extracted {count} files.")


def pack_gpak(input_dir, output_path=None):
    """Pack a directory into a .gpak archive."""
    if output_path is None:
        output_path = os.path.join(os.path.dirname(input_dir.rstrip('/\\')), "output.gpak")

    input_dir = os.path.abspath(input_dir)
    if not input_dir.endswith(os.sep):
        input_dir += os.sep

    entries = []
    for root, dirs, files in os.walk(input_dir):
        # Skip hidden dirs
        dirs[:] = [d for d in dirs if not d.startswith('.')]
        for filename in files:
            if filename.startswith('.'):
                continue
            full_path = os.path.join(root, filename)
            rel_path = full_path[len(input_dir):]
            size = os.path.getsize(full_path)
            entries.append({'path': rel_path, 'length': size, 'full_path': full_path})

    count = len(entries)
    print(f"Packing {count} files into {output_path}...")

    with open(output_path, 'wb') as f:
        write_int(f, count)

        for entry in entries:
            path_str = entry['path'].replace('\\', '/')
            write_short(f, len(path_str))
            write_text(f, path_str)
            write_int(f, entry['length'])

        for i, entry in enumerate(entries):
            with open(entry['full_path'], 'rb') as src:
                f.write(src.read())
            if (i + 1) % 500 == 0 or i == count - 1:
                print(f"  [{i+1}/{count}] {entry['path']}")

    print(f"Done! Created {output_path}")


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(1)

    command = sys.argv[1].lower()

    if command in ('-h', '--help', 'help'):
        print(__doc__)
        sys.exit(0)

    if command == 'extract':
        gpak_path = sys.argv[2] if len(sys.argv) > 2 else 'resources.gpak'
        output_dir = sys.argv[3] if len(sys.argv) > 3 else None
        extract_gpak(gpak_path, output_dir)

    elif command == 'pack':
        input_dir = sys.argv[2] if len(sys.argv) > 2 else 'Output'
        output_path = sys.argv[3] if len(sys.argv) > 3 else None
        pack_gpak(input_dir, output_path)

    elif command == 'list':
        gpak_path = sys.argv[2] if len(sys.argv) > 2 else 'resources.gpak'
        list_gpak(gpak_path)

    else:
        print(f"Unknown command: {command}")
        print(__doc__)
        sys.exit(1)


if __name__ == '__main__':
    main()

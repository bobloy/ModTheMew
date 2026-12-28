"""
GON (Glaiel Object Notation) Parser for Python
Based on the GON C++ reference: https://github.com/TylerGlaworx/GON

GON is "JSON without the crap" - no required quotes, commas, or colons.
Keys are strings, values can be strings, arrays, or nested objects.

Usage:
    from gon_parser import parse_gon, parse_gon_file, dump_gon

    data = parse_gon_file("path/to/file.gon")
    print(data["some_key"])

    # Write back
    dump_gon(data, "path/to/output.gon")
"""

from __future__ import annotations
import re
from typing import Union

GonValue = Union[str, list, dict]


class GonTokenizer:
    """Tokenizes GON text into meaningful tokens."""

    def __init__(self, text: str):
        self.text = text
        self.pos = 0
        self.length = len(text)

    def _skip_whitespace_and_comments(self):
        while self.pos < self.length:
            c = self.text[self.pos]
            if c in (' ', '\t', '\r', '\n', ',', ':', '='):
                self.pos += 1
            elif c == '/' and self.pos + 1 < self.length:
                if self.text[self.pos + 1] == '/':
                    # Line comment
                    self.pos += 2
                    while self.pos < self.length and self.text[self.pos] != '\n':
                        self.pos += 1
                elif self.text[self.pos + 1] == '*':
                    # Block comment
                    self.pos += 2
                    while self.pos + 1 < self.length:
                        if self.text[self.pos] == '*' and self.text[self.pos + 1] == '/':
                            self.pos += 2
                            break
                        self.pos += 1
                else:
                    break
            elif c == '#':
                # Hash-style line comment
                while self.pos < self.length and self.text[self.pos] != '\n':
                    self.pos += 1
            else:
                break

    def next_token(self) -> str | None:
        self._skip_whitespace_and_comments()
        if self.pos >= self.length:
            return None

        c = self.text[self.pos]

        # Structural characters
        if c in ('{', '}', '[', ']'):
            self.pos += 1
            return c

        # Quoted string
        if c == '"':
            return self._read_quoted_string()

        # Unquoted string (word)
        return self._read_unquoted_string()

    def _read_quoted_string(self) -> str:
        self.pos += 1  # skip opening quote
        result = []
        while self.pos < self.length:
            c = self.text[self.pos]
            if c == '\\' and self.pos + 1 < self.length:
                next_c = self.text[self.pos + 1]
                if next_c == 'n':
                    result.append('\n')
                elif next_c == 't':
                    result.append('\t')
                elif next_c == '"':
                    result.append('"')
                elif next_c == '\\':
                    result.append('\\')
                else:
                    result.append(next_c)
                self.pos += 2
            elif c == '"':
                self.pos += 1
                break
            else:
                result.append(c)
                self.pos += 1
        return ''.join(result)

    def _read_unquoted_string(self) -> str:
        start = self.pos
        while self.pos < self.length:
            c = self.text[self.pos]
            if c in (' ', '\t', '\r', '\n', ',', ':', '=', '{', '}', '[', ']', '"'):
                break
            if c == '/' and self.pos + 1 < self.length and self.text[self.pos + 1] in ('/', '*'):
                break
            if c == '#':
                break
            self.pos += 1
        return self.text[start:self.pos]

    def peek_token(self) -> str | None:
        saved_pos = self.pos
        token = self.next_token()
        self.pos = saved_pos
        return token


def _parse_value(tokenizer: GonTokenizer) -> GonValue:
    """Parse a single GON value (string, array, or object)."""
    token = tokenizer.peek_token()

    if token == '{':
        return _parse_object(tokenizer)
    elif token == '[':
        return _parse_array(tokenizer)
    else:
        return tokenizer.next_token()


def _parse_object(tokenizer: GonTokenizer) -> dict:
    """Parse a GON object { key value ... }"""
    tokenizer.next_token()  # consume '{'
    result = {}

    while True:
        token = tokenizer.peek_token()
        if token is None or token == '}':
            tokenizer.next_token()  # consume '}'
            break
        key = tokenizer.next_token()
        value = _parse_value(tokenizer)
        result[key] = value

    return result


def _parse_array(tokenizer: GonTokenizer) -> list:
    """Parse a GON array [ value value ... ]"""
    tokenizer.next_token()  # consume '['
    result = []

    while True:
        token = tokenizer.peek_token()
        if token is None or token == ']':
            tokenizer.next_token()  # consume ']'
            break
        result.append(_parse_value(tokenizer))

    return result


def _parse_root(tokenizer: GonTokenizer) -> dict:
    """Parse the root level of a GON file (implicit object)."""
    result = {}

    while True:
        token = tokenizer.peek_token()
        if token is None:
            break
        key = tokenizer.next_token()
        if key in ('{', '}', '[', ']'):
            continue  # skip stray structural chars at root
        value = _parse_value(tokenizer)
        result[key] = value

    return result


def parse_gon(text: str) -> dict:
    """Parse a GON string into a Python dict."""
    tokenizer = GonTokenizer(text)
    return _parse_root(tokenizer)


def parse_gon_file(path: str, encoding: str = 'utf-8') -> dict:
    """Parse a GON file into a Python dict."""
    with open(path, 'r', encoding=encoding) as f:
        return parse_gon(f.read())


def _needs_quotes(s: str) -> bool:
    """Check if a string needs to be quoted in GON output."""
    if not s:
        return True
    for c in s:
        if c in (' ', '\t', '\r', '\n', '{', '}', '[', ']', '"', ',', ':', '=', '#', '/'):
            return True
    return False


def _quote_string(s: str) -> str:
    """Quote a string for GON output."""
    escaped = s.replace('\\', '\\\\').replace('"', '\\"').replace('\n', '\\n').replace('\t', '\\t')
    return f'"{escaped}"'


def _format_value(value: GonValue, indent: int = 0, indent_str: str = '    ') -> str:
    """Format a GON value for output."""
    prefix = indent_str * indent

    if isinstance(value, dict):
        if not value:
            return '{ }'
        lines = ['{']
        for k, v in value.items():
            key_str = _quote_string(k) if _needs_quotes(k) else k
            formatted_v = _format_value(v, indent + 1, indent_str)
            if isinstance(v, dict):
                lines.append(f'{prefix}{indent_str}{key_str} {formatted_v}')
            elif isinstance(v, list):
                lines.append(f'{prefix}{indent_str}{key_str} {formatted_v}')
            else:
                lines.append(f'{prefix}{indent_str}{key_str} {formatted_v}')
        lines.append(f'{prefix}}}')
        return '\n'.join(lines)

    elif isinstance(value, list):
        # Check if all items are simple strings (no nested structures)
        if all(isinstance(item, str) for item in value) and len(value) <= 10:
            items = []
            for item in value:
                items.append(_quote_string(item) if _needs_quotes(item) else item)
            return '[' + ' '.join(items) + ']'
        else:
            lines = ['[']
            for item in value:
                formatted = _format_value(item, indent + 1, indent_str)
                lines.append(f'{prefix}{indent_str}{formatted}')
            lines.append(f'{prefix}]')
            return '\n'.join(lines)

    else:
        s = str(value)
        return _quote_string(s) if _needs_quotes(s) else s


def dump_gon(data: dict, path: str = None, indent_str: str = '    ') -> str:
    """Serialize a dict back to GON format.

    If path is provided, writes to file and returns the string.
    If path is None, just returns the GON string.
    """
    lines = []
    for key, value in data.items():
        key_str = _quote_string(key) if _needs_quotes(key) else key
        formatted = _format_value(value, 0, indent_str)
        lines.append(f'{key_str} {formatted}')

    result = '\n\n'.join(lines) + '\n'

    if path:
        with open(path, 'w', encoding='utf-8') as f:
            f.write(result)

    return result


# Convenience accessors (mirrors GON C++ API style)
def gon_int(value: GonValue, default: int = 0) -> int:
    try:
        return int(value)
    except (ValueError, TypeError):
        return default


def gon_float(value: GonValue, default: float = 0.0) -> float:
    try:
        return float(value)
    except (ValueError, TypeError):
        return default


def gon_bool(value: GonValue, default: bool = False) -> bool:
    if isinstance(value, str):
        return value.lower() in ('true', '1', 'yes')
    return default


def gon_string(value: GonValue, default: str = '') -> str:
    if isinstance(value, str):
        return value
    return default


if __name__ == '__main__':
    import sys
    if len(sys.argv) < 2:
        print("Usage: python gon_parser.py <file.gon>")
        print("  Parses and pretty-prints a GON file.")
        sys.exit(1)

    import json
    data = parse_gon_file(sys.argv[1])
    # Print as JSON for easy viewing
    print(json.dumps(data, indent=2))

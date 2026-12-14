"""Surgical edits of the game's JSONC data files (comments + trailing commas allowed).

The parser keeps the character span of every value and the // comments written above (or beside) each member, so an
edit replaces exactly one token and leaves every other byte of the file - formatting, comments, key order - untouched.
"""

import json
import re


class JsoncError(ValueError):
    pass


class Node:
    __slots__ = ("kind", "start", "end", "value", "members", "items", "comment", "trailing_comma")

    def __init__(self, kind, start):
        self.kind = kind          # object | array | string | number | bool | null
        self.start = start
        self.end = start
        self.value = None         # scalars only
        self.members = []         # object: [Member]
        self.items = []           # array: [Node]
        self.comment = ""         # comment written above / beside an array element
        self.trailing_comma = False


class Member:
    __slots__ = ("key", "key_start", "node", "comment")

    def __init__(self, key, key_start, node, comment):
        self.key = key
        self.key_start = key_start
        self.node = node
        self.comment = comment


_NUMBER = re.compile(r"-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?")


class _Parser:
    def __init__(self, text):
        self.t = text
        self.i = 0
        self.pending = []      # comments seen since the last member / element

    # --- whitespace + comments -------------------------------------------------------------------------------------
    def skip(self):
        t = self.t
        while self.i < len(t):
            c = t[self.i]
            if c in " \t\r\n﻿":
                self.i += 1
            elif t.startswith("//", self.i):
                end = t.find("\n", self.i)
                end = len(t) if end < 0 else end
                self.pending.append(t[self.i + 2:end].strip())
                self.i = end
            elif t.startswith("/*", self.i):
                end = t.find("*/", self.i + 2)
                if end < 0:
                    raise JsoncError(f"unclosed /* comment at {self.i}")
                self.pending.append(t[self.i + 2:end].strip())
                self.i = end + 2
            else:
                break

    def take_comment(self):
        text = "\n".join(c for c in self.pending if c)
        self.pending = []
        return text

    def same_line_comment(self):
        """A // comment after a value on the same line belongs to that value."""
        t = self.t
        j = self.i
        while j < len(t) and t[j] in " \t":
            j += 1
        if j < len(t) and t[j] == ",":
            j += 1
            while j < len(t) and t[j] in " \t":
                j += 1
        if t.startswith("//", j):
            end = t.find("\n", j)
            end = len(t) if end < 0 else end
            return t[j + 2:end].strip()
        return ""

    # --- values -----------------------------------------------------------------------------------------------------
    def value(self):
        self.skip()
        t = self.t
        if self.i >= len(t):
            raise JsoncError("unexpected end of file")
        c = t[self.i]
        if c == "{":
            return self.obj()
        if c == "[":
            return self.arr()
        if c == '"':
            n = Node("string", self.i)
            n.value = self.string()
            n.end = self.i
            return n
        for word, kind, val in (("true", "bool", True), ("false", "bool", False), ("null", "null", None)):
            if t.startswith(word, self.i):
                n = Node(kind, self.i)
                n.value = val
                self.i += len(word)
                n.end = self.i
                return n
        m = _NUMBER.match(t, self.i)
        if m:
            n = Node("number", self.i)
            txt = m.group(0)
            n.value = int(txt) if re.fullmatch(r"-?\d+", txt) else float(txt)
            self.i = m.end()
            n.end = self.i
            return n
        raise JsoncError(f"unexpected character {c!r} at line {t.count(chr(10), 0, self.i) + 1}")

    def string(self):
        t = self.t
        j = self.i + 1
        while j < len(t):
            if t[j] == "\\":
                j += 2
                continue
            if t[j] == '"':
                break
            j += 1
        else:
            raise JsoncError(f"unclosed string at {self.i}")
        raw = t[self.i:j + 1]
        self.i = j + 1
        return json.loads(raw)

    def obj(self):
        n = Node("object", self.i)
        self.i += 1
        while True:
            self.skip()
            if self.t[self.i] == "}":
                self.i += 1
                n.end = self.i
                self.pending = []
                return n
            if self.t[self.i] != '"':
                raise JsoncError(f"expected a key at line {self.t.count(chr(10), 0, self.i) + 1}")
            comment = self.take_comment()
            key_start = self.i
            key = self.string()
            self.skip()
            if self.t[self.i] != ":":
                raise JsoncError(f"expected ':' after {key!r}")
            self.i += 1
            child = self.value()
            side = self.same_line_comment()
            if side:
                comment = (comment + "\n" + side).strip()
            n.members.append(Member(key, key_start, child, comment))
            n.trailing_comma = False
            self.skip_inline_ws()
            if self.t[self.i] == ",":
                self.i += 1
                n.trailing_comma = True
                if side:
                    self.drop_same_line_comment()
                continue
            if side:
                self.drop_same_line_comment()
            self.skip()
            if self.t[self.i] == ",":
                self.i += 1
                n.trailing_comma = True

    def arr(self):
        n = Node("array", self.i)
        self.i += 1
        while True:
            self.skip()
            if self.t[self.i] == "]":
                self.i += 1
                n.end = self.i
                self.pending = []
                return n
            comment = self.take_comment()
            child = self.value()
            side = self.same_line_comment()
            child.comment = (comment + "\n" + side).strip() if side else comment
            n.items.append(child)
            n.trailing_comma = False
            self.skip_inline_ws()
            if self.t[self.i] == ",":
                self.i += 1
                n.trailing_comma = True
            if side:
                self.drop_same_line_comment()
            self.skip()
            if self.i < len(self.t) and self.t[self.i] == ",":
                self.i += 1
                n.trailing_comma = True

    def skip_inline_ws(self):
        while self.i < len(self.t) and self.t[self.i] in " \t\r\n":
            self.i += 1

    def drop_same_line_comment(self):
        """Skip the same-line comment already attached, so it does not also land on the next member."""
        t = self.t
        j = self.i
        while j < len(t) and t[j] in " \t":
            j += 1
        if t.startswith("//", j):
            end = t.find("\n", j)
            self.i = len(t) if end < 0 else end


def parse(text):
    p = _Parser(text)
    p.skip()
    header = p.take_comment()
    root = p.value()
    p.skip()
    if p.i < len(text):
        raise JsoncError(f"text after the root value at line {text.count(chr(10), 0, p.i) + 1}")
    root.comment = header
    return root


# --- navigation -----------------------------------------------------------------------------------------------------
def find(root, path):
    """Node at path (list of keys / indices). Raises KeyError when it does not exist."""
    node = root
    for step in path:
        if node.kind == "object":
            for m in node.members:
                if m.key == step:
                    node = m.node
                    break
            else:
                raise KeyError(step)
        elif node.kind == "array":
            if not isinstance(step, int) or not 0 <= step < len(node.items):
                raise KeyError(step)
            node = node.items[step]
        else:
            raise KeyError(step)
    return node


def to_plain(node):
    if node.kind == "object":
        return {m.key: to_plain(m.node) for m in node.members}
    if node.kind == "array":
        return [to_plain(x) for x in node.items]
    return node.value


def to_client(node):
    """Compact tree for the browser: values plus the comments."""
    if node.kind == "object":
        return {"t": "o", "c": node.comment, "m": [[m.key, to_client(m.node), m.comment] for m in node.members]}
    if node.kind == "array":
        return {"t": "a", "c": node.comment, "i": [to_client(x) for x in node.items]}
    return {"t": node.kind[0], "v": node.value, "c": node.comment}


# --- edits ----------------------------------------------------------------------------------------------------------
def scalar_text(value):
    if isinstance(value, bool) or value is None:
        return json.dumps(value)
    if isinstance(value, float) and value.is_integer() and abs(value) < 1e15:
        return str(int(value))
    return json.dumps(value, ensure_ascii=False)


def coerce(old_node, value):
    """Keep a value the type of the one it replaces (numbers stay numbers, strings stay strings)."""
    kind = old_node.kind if old_node is not None else None
    if kind == "number":
        if isinstance(value, bool):
            raise JsoncError("expected a number")
        if isinstance(value, str):
            value = value.strip()
            try:
                value = int(value) if re.fullmatch(r"-?\d+", value) else float(value)
            except ValueError:
                raise JsoncError(f"'{value}' is not a number")
        if not isinstance(value, (int, float)) or value != value or value in (float("inf"), float("-inf")):
            raise JsoncError("expected a finite number")
        return value
    if kind == "bool":
        if isinstance(value, str):
            low = value.strip().lower()
            if low not in ("true", "false"):
                raise JsoncError("expected true or false")
            return low == "true"
        if not isinstance(value, bool):
            raise JsoncError("expected true or false")
        return value
    if kind == "string":
        if not isinstance(value, str):
            raise JsoncError("expected text")
        return value
    if kind == "null":
        return value
    if isinstance(value, (dict, list)):
        raise JsoncError("only single values can be edited here")
    return value


def set_value(text, path, value, expected):
    """Replace the scalar at path. expected = the value the editor showed (stale page / other writer check)."""
    root = parse(text)
    node = find(root, path)
    if node.kind in ("object", "array"):
        raise JsoncError("that is a group, not a single value")
    if expected is not _MISSING and not _same(node.value, expected):
        raise JsoncError(f"the file changed under you: it now holds {scalar_text(node.value)}, the page showed {scalar_text(expected)}. Reloaded.")
    new_value = coerce(node, value)
    token = scalar_text(new_value)
    if node.kind == "number" and "." in text[node.start:node.end] and re.fullmatch(r"-?\d+", token):
        token += ".0"   # the file wrote 3.0: keep it a decimal (3.0 -> 4.0, never 4)
    new_text = text[:node.start] + token + text[node.end:]
    if not _same(to_plain(find(parse(new_text), path)), new_value):
        raise JsoncError("internal: the edit did not land where expected")
    return new_text, node.value, new_value


def add_key(text, path, key, value):
    """Add key: value to the object at path (a blank spreadsheet cell). Keeps the file's layout."""
    root = parse(text)
    obj = find(root, path)
    if obj.kind != "object":
        raise JsoncError("can only add a field to an object")
    if any(m.key == key for m in obj.members):
        raise JsoncError(f"'{key}' is already there")
    nl = "\r\n" if "\r\n" in text else "\n"
    one_line = "\n" not in text[obj.start:obj.end]
    if isinstance(value, list) and value and all(isinstance(v, dict) for v in value) and not one_line and obj.members:
        # a new list of rows (a loot list): one row per line, like the rest of the data files
        ind = _indent_of(text, obj.members[-1].key_start)
        shown = "[" + nl + ("," + nl).join(ind + "  " + json.dumps(v, ensure_ascii=False) for v in value) + nl + ind + "]"
    elif isinstance(value, (dict, list)):
        shown = json.dumps(value, ensure_ascii=False)
    else:
        shown = scalar_text(value)
    pair = json.dumps(key) + ": " + shown
    if not obj.members:
        insert_at = obj.start + 1
        new_text = text[:insert_at] + (" " + pair + " " if one_line else nl + _indent_of(text, obj.start) + "  " + pair + nl + _indent_of(text, obj.start)) + text[obj.end - 1:]
    else:
        last = obj.members[-1].node
        insert_at = last.end
        if one_line:
            piece = ", " + pair
        else:
            piece = "," + nl + _indent_of(text, obj.members[-1].key_start) + pair
        new_text = text[:insert_at] + piece + text[insert_at:]
    check = parse(new_text)
    if to_plain(find(check, path + [key])) != value:
        raise JsoncError("internal: the new field did not land where expected")
    return new_text


def duplicate_item(text, path):
    """Copy the array element at path (last step an index) and insert the copy right after it."""
    root = parse(text)
    arr = find(root, path[:-1])
    idx = path[-1]
    if arr.kind != "array" or not isinstance(idx, int) or not 0 <= idx < len(arr.items):
        raise JsoncError("can only duplicate a row of a list")
    item = arr.items[idx]
    body = text[item.start:item.end]
    nl = "\r\n" if "\r\n" in text else "\n"
    prev_end = arr.items[idx - 1].end if idx > 0 else arr.start + 1
    multiline = "\n" in text[prev_end:item.start]
    comma = _comma_after(text, item.end)
    line_end = _line_end(text, item.end)
    rest = text[comma + 1:line_end].strip() if comma is not None and comma < line_end else None
    if multiline and rest is not None and (rest == "" or rest.startswith("//")):
        # one row per line; the row keeps its own comma (and any // note): the copy goes on the next line
        new_text = text[:line_end] + nl + _indent_of(text, item.start) + body + "," + text[line_end:]
    elif multiline and comma is None:   # the last row of a one-per-line list
        new_text = text[:item.end] + "," + nl + _indent_of(text, item.start) + body + text[item.end:]
    else:
        new_text = text[:item.end] + ", " + body + text[item.end:]
    check = find(parse(new_text), path[:-1])
    if len(check.items) != len(arr.items) + 1 or to_plain(check.items[idx + 1]) != to_plain(item):
        raise JsoncError("internal: the copy did not land where expected")
    return new_text, to_plain(item)


def delete_item(text, path):
    """Remove the array element at path with one separating comma; the other rows' comments stay."""
    root = parse(text)
    arr = find(root, path[:-1])
    idx = path[-1]
    if arr.kind != "array" or not isinstance(idx, int) or not 0 <= idx < len(arr.items):
        raise JsoncError("can only delete a row of a list")
    item = arr.items[idx]
    comma = _comma_after(text, item.end)
    if comma is not None:
        # "ITEM," (its own comma follows it): remove both, plus the line when nothing else is on it
        end = comma + 1
        while end < len(text) and text[end] in " \t":
            end += 1
        start, end = _whole_lines(text, item.start, end)
        if start == item.start and idx > 0 and (end >= len(text) or text[end] in "\r\n"):
            # last on a line it shares with the row before: 'a, ITEM,' + newline -> 'a,' + newline (no dangling space)
            start = _comma_after(text, arr.items[idx - 1].end) + 1
        new_text = text[:start] + text[end:]
    elif idx > 0:
        # the last row without a trailing comma: drop the comma in front of it instead
        prev_comma = _comma_after(text, arr.items[idx - 1].end)
        if prev_comma is None:
            raise JsoncError("internal: no comma before the last row")
        start, end = _whole_lines(text, item.start, item.end)
        if start == item.start:   # rows share a line: "a, ITEM"
            new_text = text[:prev_comma] + text[item.end:]
        else:
            new_text = text[:prev_comma] + text[prev_comma + 1:start] + text[end:]
    else:
        start, end = _whole_lines(text, item.start, item.end)
        new_text = text[:start] + text[end:]
    if len(find(parse(new_text), path[:-1]).items) != len(arr.items) - 1:
        raise JsoncError("internal: the row did not go away cleanly")
    return new_text, to_plain(item)


def _comma_after(text, pos):
    """Index of the comma right after a value (only whitespace between), else None."""
    j = pos
    while j < len(text) and text[j] in " \t\r\n":
        j += 1
    return j if j < len(text) and text[j] == "," else None


def _line_end(text, pos):
    """Index of the end of pos's line (before \\r\\n or \\n)."""
    end = text.find("\n", pos)
    if end < 0:
        return len(text)
    return end - 1 if end > 0 and text[end - 1] == "\r" else end


def _whole_lines(text, start, end):
    """Grow [start, end) to whole lines (newline included) when nothing else shares them; a trailing // note goes too."""
    line_start = text.rfind("\n", 0, start) + 1
    if text[line_start:start].strip():
        return start, end
    nl = text.find("\n", end)
    nl = len(text) if nl < 0 else nl
    tail = text[end:nl].strip()
    if tail and not tail.startswith("//"):
        return start, end
    return line_start, min(nl + 1, len(text))


def _indent_of(text, pos):
    line_start = text.rfind("\n", 0, pos) + 1
    j = line_start
    while j < len(text) and text[j] in " \t":
        j += 1
    return text[line_start:j]


class _Missing:
    pass


_MISSING = _Missing()


def _same(a, b):
    if isinstance(a, bool) or isinstance(b, bool):
        return a is b or a == b and type(a) is type(b)
    if isinstance(a, (int, float)) and isinstance(b, (int, float)):
        return abs(float(a) - float(b)) <= 1e-9 * max(1.0, abs(float(a)))
    return a == b

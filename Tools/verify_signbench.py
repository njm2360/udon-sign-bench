"""SignBench のログ出力を、Python で計算した期待値と照合する。

使い方:
    python verify_signbench.py <VRChat のログ> [--json <入力のファイル>] [--table <TextAsset にした JSON>]

パターンごとに、ログ中の最後の測定を照合する。
入力の JSON は項目 a の出力を base64url デコードして得る。--json を付けると、ファイルの内容とも比べる。
項目 a のないパターン (2、4、5、6、7) で元の JSON と比べるには --json が要る。
--json のファイルは、JSON か、入力欄に入れたセーブ URL。
ビットマップ (項目 h) のビット位置は、--table の JSON の ID リストの順で決まる。--table を省くと --json のファイルを使う。
"""

import argparse
import base64
import hashlib
import hmac
import re
import sys
import zlib

MASK64 = 0xFFFFFFFFFFFFFFFF


def rotl(x: int, b: int) -> int:
    return ((x << b) | (x >> (64 - b))) & MASK64


def siphash24(key: bytes, data: bytes) -> int:
    assert len(key) == 16
    k0 = int.from_bytes(key[:8], "little")
    k1 = int.from_bytes(key[8:], "little")
    v0 = k0 ^ 0x736F6D6570736575
    v1 = k1 ^ 0x646F72616E646F6D
    v2 = k0 ^ 0x6C7967656E657261
    v3 = k1 ^ 0x7465646279746573

    def sipround() -> None:
        nonlocal v0, v1, v2, v3
        v0 = (v0 + v1) & MASK64
        v1 = rotl(v1, 13) ^ v0
        v0 = rotl(v0, 32)
        v2 = (v2 + v3) & MASK64
        v3 = rotl(v3, 16) ^ v2
        v0 = (v0 + v3) & MASK64
        v3 = rotl(v3, 21) ^ v0
        v2 = (v2 + v1) & MASK64
        v1 = rotl(v1, 17) ^ v2
        v2 = rotl(v2, 32)

    tail = len(data) % 8
    padded = data[: len(data) - tail] + data[len(data) - tail :].ljust(7, b"\0") + bytes([len(data) & 0xFF])
    for i in range(0, len(padded), 8):
        m = int.from_bytes(padded[i : i + 8], "little")
        v3 ^= m
        sipround()
        sipround()
        v0 ^= m

    v2 ^= 0xFF
    for _ in range(4):
        sipround()
    return v0 ^ v1 ^ v2 ^ v3


def check_siphash_reference() -> None:
    """論文 (Aumasson, Bernstein "SipHash: a fast short-input PRF") の付録 A と、参照実装 vectors.h の先頭の値。"""
    key = bytes(range(16))
    vectors = {
        0: 0x726FDB47DD0E0E31,
        1: 0x74F839C593DC67FD,
        15: 0xA129CA6149BE45E5,  # 論文の付録 A
    }
    for length, expected in vectors.items():
        actual = siphash24(key, bytes(range(length)))
        if actual != expected:
            sys.exit(f"SipHash の参照実装がテストベクターと一致しない (長さ {length}): {actual:016x}")


def b64url(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).decode().rstrip("=")


def b64url_decode(text: str) -> bytes:
    return base64.urlsafe_b64decode(text + "=" * (-len(text) % 4))


LINE = re.compile(r"\[SignBench\] ([a-l]) \S+ ms=(\S+) in=(\d+) out=(\d+) value=(\S+)")
START = re.compile(r"\[SignBench\] start pattern=(\d+) n=(\d+ chain=\d+ hmac=\S+) key=(.*)$")

ID_LIST_KEY = '"l_achieve"'


def find_id_list(text: str):
    """ID リストの ID と、角括弧の位置を返す。リストがなければ None。"""
    key = text.find(ID_LIST_KEY)
    start = text.find("[", key) if key >= 0 else -1
    end = text.find("]", start) if start >= 0 else -1
    if end < 0:
        return None
    body = text[start + 1 : end].strip()
    try:
        ids = [int(part) for part in body.split(",")] if body else []
    except ValueError:
        return None
    return ids, start, end


def build_bitmap(ids: list, table_ids: list) -> bytes:
    """位置 p は、バイト p >> 3 のビット p & 7。表にない ID は入れない。"""
    position = {id_: i for i, id_ in enumerate(table_ids)}
    bitmap = bytearray((len(table_ids) + 7) // 8)
    for id_ in ids:
        if id_ in position:
            bitmap[position[id_] >> 3] |= 1 << (position[id_] & 7)
    return bytes(bitmap)
TOTAL = re.compile(r"\[SignBench\] total pattern=(\d+) ms=(\S+) data=(\d+)")


def parse_log(path: str) -> dict:
    """パターンごとに、ログ中の最後の測定を返す。"""
    runs = {}
    run = None
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            line = line.rstrip("\r\n")
            m = START.search(line)
            if m:
                run = {"n": m.group(2), "key": m.group(3), "items": {}, "total": None}
                runs[m.group(1)] = run
                continue
            if run is None:
                continue
            m = LINE.search(line)
            if m:
                run["items"][m.group(1)] = {
                    "ms": m.group(2),
                    "in": int(m.group(3)),
                    "out": int(m.group(4)),
                    "value": m.group(5),
                }
                continue
            m = TOTAL.search(line)
            if m:
                run["total"] = (m.group(2), int(m.group(3)))
    return runs


def verify_run(run: dict, file_bytes, table_ids) -> bool:
    items = run["items"]
    key_bytes = run["key"].encode()
    sip_key = key_bytes[:16].ljust(16, b"\0")
    results = []

    def check(name: str, ok: bool, detail: str = "") -> None:
        results.append(ok)
        print(f"  {name} {'OK' if ok else 'NG'} {items[name]['ms']} ms"
              f" in={items[name]['in']} out={items[name]['out']}{' ' + detail if detail else ''}")

    # 入力の JSON は、項目 a があればその出力から、なければ --json のファイルから得る
    json_bytes = file_bytes
    a = None
    if "a" in items:
        a = items["a"]["value"]
        json_bytes = b64url_decode(a)
        ok = a == b64url(json_bytes) and items["a"]["in"] == len(json_bytes) and items["a"]["out"] == len(a)
        detail = ""
        if file_bytes is not None and file_bytes != json_bytes:
            ok = False
            detail = "(--json のファイルと一致しない)"
        check("a", ok, detail)

    deflated = None
    if "b" in items:
        deflated = b64url_decode(items["b"]["value"])
        try:
            inflated = zlib.decompress(deflated, -15)
        except zlib.error as e:
            check("b", False, f"(inflate に失敗: {e})")
        else:
            ok = items["b"]["in"] == len(inflated) and items["b"]["out"] == len(deflated)
            if json_bytes is None:
                detail = "(元の JSON との比較は --json が必要)"
            else:
                ok = ok and inflated == json_bytes
                detail = f"(zlib レベル6 は {len(zlib.compress(json_bytes, 6)[2:-4])} バイト)"
            check("b", ok, detail)

    c = None
    if "c" in items:
        c = items["c"]["value"]
        check("c", deflated is not None and c == b64url(deflated)
              and items["c"]["in"] == len(deflated) and items["c"]["out"] == len(c))

    h = None
    if "h" in items:
        h = items["h"]["value"]
        bitmap = b64url_decode(h)
        ok = h == b64url(bitmap) and items["h"]["out"] == len(bitmap)
        id_list = find_id_list(file_bytes.decode()) if file_bytes is not None else None
        if id_list is None or table_ids is None:
            detail = "(元の ID リストとの比較は --json が必要)"
        else:
            ok = ok and items["h"]["in"] == len(id_list[0]) and bitmap == build_bitmap(id_list[0], table_ids)
            detail = f"(表にない ID は {len(set(id_list[0]) - set(table_ids))} 個)"
        check("h", ok, detail)

    i = None
    if "i" in items:
        i = items["i"]["value"]
        bitmap_json = b64url_decode(i)
        ok = i == b64url(bitmap_json) and items["i"]["in"] == len(bitmap_json) and items["i"]["out"] == len(i)
        detail = ""
        if file_bytes is not None and h is not None:
            text = file_bytes.decode()
            id_list = find_id_list(text)
            ok = ok and id_list is not None and bitmap_json.decode() == text[: id_list[1]] + f'"{h}"' + text[id_list[2] + 1 :]
        else:
            detail = "(元の JSON との比較は --json が必要)"
        check("i", ok, detail)

    for name, message in (("d", a), ("e", c), ("j", i)):
        if name in items:
            check(name, message is not None and items[name]["in"] == len(message)
                  and items[name]["value"] == hmac.new(key_bytes, message.encode(), hashlib.sha256).hexdigest())

    for name, message in (("f", a), ("g", c), ("k", i)):
        if name in items:
            check(name, message is not None and items[name]["in"] == len(message)
                  and items[name]["value"] == f"{siphash24(sip_key, message.encode()):016x}")

    if "l" in items:
        check("l", i is not None and items["l"]["in"] == len(b64url_decode(i))
              and items["l"]["value"] == f"{siphash24(sip_key, b64url_decode(i)):016x}")

    if run["total"] is None:
        print("  total の行がない (測定が途中で止まっている)")
        return False
    print(f"  total {run['total'][0]} ms data={run['total'][1]}")
    return all(results)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("log")
    parser.add_argument("--json")
    parser.add_argument("--table")
    args = parser.parse_args()

    check_siphash_reference()

    def read_json(path: str) -> bytes:
        with open(path, "rb") as f:
            data = f.read()
        # TextAsset.text は BOM を除いた文字列を返す
        if data.startswith(b"\xef\xbb\xbf"):
            data = data[3:]
        # セーブ URL の場合は、data パラメータを base64url デコードしたものが JSON
        m = re.match(rb"\s*https?://[^?]*\?(?:[^&]*&)*?data=([^&\s]*)", data)
        return b64url_decode(m.group(1).decode()) if m else data

    file_bytes = read_json(args.json) if args.json else None
    table_bytes = read_json(args.table) if args.table else file_bytes
    table_ids = None
    if table_bytes is not None:
        id_list = find_id_list(table_bytes.decode())
        if id_list is not None:
            table_ids = id_list[0]

    runs = parse_log(args.log)
    if not runs:
        sys.exit("ログに [SignBench] start の行がない")

    ok = True
    for pattern in sorted(runs):
        print(f"pattern {pattern} n={runs[pattern]['n']}")
        ok = verify_run(runs[pattern], file_bytes, table_ids) and ok
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())

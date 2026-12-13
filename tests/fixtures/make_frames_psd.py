"""口パク・目パチのコマを別のフォルダから持ってくるときのテスト用の小さな PSD（frames.psd）を作る（v1.3.1）。
PSD の形式を直接書く（8bit RGB、無圧縮。make_mask_psd.py と同じ書き方に、非表示を足した）。追加のパッケージは不要。

キャンバス 24x8。左（x0-7）が口、真ん中（x8-15）が目。
  bg                     灰色 (128,128,128) の全面
  mouth/open             （表示）  *smile 赤（表示）、*wide 緑（非表示）
  mouth/closed           （非表示・不透明度 128）  *shut 青（非表示）、*shut:flipx 紫（非表示）、*grin 黄（表示）
  eyes                   （表示）  *open_eye 白（表示）
  eyes_closed            （非表示）  *closed_eye 水色（表示）
口を「開き」「閉じ」の2フォルダに分け、「閉じ」は非表示にしてある立ち絵を模している。
"""
import struct, sys

W, H = 24, 8
out = sys.argv[1] if len(sys.argv) > 1 else "frames.psd"


def pascal(name):
    b = name.encode("ascii")
    s = bytes([len(b)]) + b
    while len(s) % 4:
        s += b"\0"
    return s


def block(key, data):
    return b"8BIM" + key + struct.pack(">I", len(data)) + data


class Layer:
    def __init__(self, name, rect=(0, 0, 0, 0), color=None, blend=b"norm", opacity=255,
                 section=None, section_blend=None, mask=None, hidden=False):
        self.name, self.rect, self.color, self.blend, self.opacity = name, rect, color, blend, opacity
        self.section, self.section_blend, self.mask = section, section_blend, mask  # mask = (rect, default, values)
        self.hidden = hidden

    def channels(self):
        t, l, b, r = self.rect
        n = (b - t) * (r - l)
        if self.color is None:
            chans = [(-1, b""), (0, b""), (1, b""), (2, b"")]
        else:
            cr, cg, cb = self.color
            chans = [(-1, bytes([255]) * n), (0, bytes([cr]) * n), (1, bytes([cg]) * n), (2, bytes([cb]) * n)]
        if self.mask:
            chans.append((-2, bytes(self.mask[2])))
        return chans

    def record(self):
        t, l, b, r = self.rect
        chans = self.channels()
        s = struct.pack(">iiiiH", t, l, b, r, len(chans))
        for cid, data in chans:
            s += struct.pack(">hI", cid, len(data) + 2)
        s += b"8BIM" + self.blend + bytes([self.opacity, 0, 0x02 if self.hidden else 0, 0])  # 0x02 = 非表示
        extra = b""
        if self.mask:
            (mt, ml, mb, mr), default, _ = self.mask
            extra += struct.pack(">IiiiiBBxx", 20, mt, ml, mb, mr, default, 0)
        else:
            extra += struct.pack(">I", 0)
        extra += struct.pack(">I", 0)  # ブレンド条件なし
        extra += pascal(self.name)
        if self.section is not None:
            d = struct.pack(">I", self.section)
            if self.section_blend:
                d += b"8BIM" + self.section_blend
            extra += block(b"lsct", d)
        s += struct.pack(">I", len(extra)) + extra
        return s

    def image(self):
        return b"".join(struct.pack(">H", 0) + data for _, data in self.channels())


def group(name, children_bottom_up, opacity=255, hidden=False):
    """フォルダ（下から：区切り、中身、フォルダ本体）"""
    end = Layer("</Layer group>", section=3)
    head = Layer(name, opacity=opacity, section=1, section_blend=b"norm", hidden=hidden)
    return [end] + children_bottom_up + [head]


M = (0, 0, H, 8)   # 口の範囲
E = (0, 8, H, 16)  # 目の範囲
layers = [Layer("bg", (0, 0, H, W), (128, 128, 128))]
layers += group("mouth", group("open", [Layer("*wide", M, (0, 255, 0), hidden=True), Layer("*smile", M, (255, 0, 0))])
                + group("closed", [Layer("*grin", M, (255, 255, 0)), Layer("*shut:flipx", M, (255, 0, 255), hidden=True),
                                   Layer("*shut", M, (0, 0, 255), hidden=True)], opacity=128, hidden=True))
layers += group("eyes_closed", [Layer("*closed_eye", E, (0, 255, 255))], hidden=True)
layers += group("eyes", [Layer("*open_eye", E, (255, 255, 255))])

info = struct.pack(">h", len(layers)) + b"".join(l.record() for l in layers) + b"".join(l.image() for l in layers)
if len(info) % 2:
    info += b"\0"
lmi = struct.pack(">I", len(info)) + info + struct.pack(">I", 0)

psd = b"8BPS" + struct.pack(">H6xHIIHH", 1, 3, H, W, 8, 3)
psd += struct.pack(">I", 0) + struct.pack(">I", 0)
psd += struct.pack(">I", len(lmi)) + lmi
psd += struct.pack(">H", 0) + bytes([128]) * (W * H * 3)  # 統合画像（使わない）
open(out, "wb").write(psd)
print(out, len(psd), "bytes")

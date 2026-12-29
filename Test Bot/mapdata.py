# -*- coding: utf-8 -*-
"""地图通行表（P3 地基，2026-11-05）：直接读 `Terrain\\*.att`，算「哪格能站、哪格是安全区、怎么绕过去」。

数据源（与重写侧同源，`MapCollisionTables.cs` 的装载器注释逐条对齐）：
  - `Data/Move/MapAttribute.xml`：`MapNumber → FileName`（0 = Lorencia = `Terrain1.att`）；
  - `Data/Terrain/<FileName>`：`[0]` 忽略 · `[1]` 宽−1 · `[2]` 高−1 · 随后 `width×height` 字节；
  - 判据（`_teleport_gate.c` 0x1404ad3a7）：`(cell & 4) == 0 ∧ (cell & 8) == 0` 可落；
    `cell & 1` = 安全区（怪物落点另有一道 `&1` 排除门）。

为什么要有它：上一轮 8 方向探针显示 **E/SE 在 (137,145) 被挡**、`damage_watch` 南行 12 步全废 ——
bot 没有地形表就只能撞墙。有了它，P3 的「走到某点」和 `dual_walk_check` 的靠近都能变成一次 BFS。

用法（仓库根执行）:
    python "Test Bot/mapdata.py" --map 0 --cell 137 145
    python "Test Bot/mapdata.py" --map 0 --dirs 137 145
    python "Test Bot/mapdata.py" --map 0 --path 137,148 113,131
"""
import argparse
import collections
import os
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

#: 默认数据根：重写侧的 Data 目录（与原版 MUPAK 同布局镜像）
DEFAULT_DATA = os.path.join(os.path.dirname(HERE), "S21-GameServer", "Data")
MASK_OCCUPIED = 0x04
MASK_BLOCKED = 0x08
MASK_SAFE = 0x01

#: 8 方向 → (dx, dy)；与 `bot_frames.Bot.DIRS` / 原版 `word_140826940` 同一张表
DIRS = ((-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0))
DIR_NAMES = ("NW", "N", "NE", "E", "SE", "S", "SW", "W")


class Terrain:
    """一张地图的通行位图。`walkable` 恒按 `&4 / &8` 判；越界 = 不可落。"""

    __slots__ = ("map_no", "file_name", "width", "height", "cells")

    def __init__(self, map_no, file_name, width, height, cells):
        self.map_no, self.file_name = map_no, file_name
        self.width, self.height, self.cells = width, height, cells

    def cell(self, x, y):
        if not (0 <= x < self.width and 0 <= y < self.height):
            return None
        return self.cells[x + self.width * y]

    def walkable(self, x, y):
        c = self.cell(x, y)
        return c is not None and (c & MASK_OCCUPIED) == 0 and (c & MASK_BLOCKED) == 0

    def safe_zone(self, x, y):
        c = self.cell(x, y)
        return bool(c is not None and (c & MASK_SAFE))

    def dirs_walkable(self, x, y, require_orthogonal=False):
        """从 (x,y) 出发，哪几个方向的目标格可落。`require_orthogonal` = 斜走还要求两正交邻格可落。"""
        out = []
        for d, (dx, dy) in enumerate(DIRS):
            nx, ny = x + dx, y + dy
            if not self.walkable(nx, ny):
                continue
            if require_orthogonal and dx and dy:
                if not (self.walkable(x + dx, y) and self.walkable(x, y + dy)):
                    continue
            out.append(d)
        return out

    def path(self, start, goal, require_orthogonal=False, limit=200000):
        """BFS（8 邻，单位代价）。返回 [(x,y), …]（含首尾）；不可达返回 []。"""
        start, goal = (start[0], start[1]), (goal[0], goal[1])
        if not self.walkable(*start) or not self.walkable(*goal):
            return []
        q = collections.deque([start])
        prev = {start: None}
        while q and len(prev) < limit:
            cur = q.popleft()
            if cur == goal:
                break
            for d, (dx, dy) in enumerate(DIRS):
                nxt = (cur[0] + dx, cur[1] + dy)
                if nxt in prev or not self.walkable(*nxt):
                    continue
                if require_orthogonal and dx and dy:
                    if not (self.walkable(cur[0] + dx, cur[1]) and self.walkable(cur[0], cur[1] + dy)):
                        continue
                prev[nxt] = cur
                q.append(nxt)
        if goal not in prev:
            return []
        out = []
        cur = goal
        while cur is not None:
            out.append(cur)
            cur = prev[cur]
        return list(reversed(out))


class MapData:
    """MapAttribute.xml + Terrain 文件的最小装载器（缺文件 = 空像 = 全放行，照原版）。"""

    def __init__(self, data_root=None):
        self.data_root = data_root or DEFAULT_DATA
        self.attr_path = os.path.join(self.data_root, "Move", "MapAttribute.xml")
        self.terrain_dir = os.path.join(self.data_root, "Terrain")
        self.files = {}
        if os.path.exists(self.attr_path):
            for row in ET.parse(self.attr_path).getroot().findall("Map"):
                num = int(row.get("MapNumber", "-1"))
                if 0 <= num <= 0xF4:
                    self.files[num] = row.get("FileName", "")
        self._cache = {}

    def load(self, map_no):
        """装载（带缓存）。文件缺失返回 None ⇒ 调用方按「全放行」处理。"""
        if map_no in self._cache:
            return self._cache[map_no]
        name = self.files.get(map_no)
        t = None
        if name:
            p = os.path.join(self.terrain_dir, name)
            if os.path.exists(p):
                with open(p, "rb") as fh:
                    raw = fh.read()
                w, h = raw[1] + 1, raw[2] + 1
                cells = raw[3:3 + w * h]
                if len(cells) == w * h:
                    t = Terrain(map_no, name, w, h, cells)
        self._cache[map_no] = t
        return t

    def describe(self, map_no):
        t = self.load(map_no)
        if t is None:
            return {"map": map_no, "file": self.files.get(map_no), "loaded": False,
                    "note": "缺文件/未装载 ⇒ 照原版零尺寸像：全放行"}
        return {"map": map_no, "file": t.file_name, "loaded": True,
                "size": [t.width, t.height],
                "safe_cells": sum(1 for c in t.cells if c & MASK_SAFE),
                "occupied_cells": sum(1 for c in t.cells if c & MASK_OCCUPIED),
                "blocked_cells": sum(1 for c in t.cells if c & MASK_BLOCKED)}


def main():
    ap = argparse.ArgumentParser(description="地图通行表：可落/安全区/寻路")
    ap.add_argument("--data", default=None, help="Data 根（含 Move/MapAttribute.xml 与 Terrain/）")
    ap.add_argument("--map", type=int, default=0)
    ap.add_argument("--cell", nargs=2, type=int, metavar=("X", "Y"))
    ap.add_argument("--dirs", nargs=2, type=int, metavar=("X", "Y"))
    ap.add_argument("--path", nargs=2, metavar=("X,Y", "X,Y"))
    a = ap.parse_args()

    md = MapData(a.data)
    print("[i]", md.describe(a.map))
    t = md.load(a.map)
    if t is None:
        print("[x] 该图没有地形文件（全放行）")
        return 2
    if a.cell:
        x, y = a.cell
        c = t.cell(x, y)
        print(f"cell({x},{y}) = {c:02X}" if c is not None else f"({x},{y}) 越界")
        print(f"  walkable={t.walkable(x, y)} safe={t.safe_zone(x, y)}")
    if a.dirs:
        x, y = a.dirs
        ds = t.dirs_walkable(x, y)
        print(f"({x},{y}) 可走方向: {[(d, DIR_NAMES[d]) for d in ds]}")
    if a.path:
        sx, sy = [int(v) for v in a.path[0].split(",")]
        gx, gy = [int(v) for v in a.path[1].split(",")]
        p = t.path((sx, sy), (gx, gy))
        print(f"path ({sx},{sy}) → ({gx},{gy}): {len(p)} 格" if p else "不可达")
        if p:
            print("  头 8 步:", p[:8])
    return 0


if __name__ == "__main__":
    sys.exit(main())
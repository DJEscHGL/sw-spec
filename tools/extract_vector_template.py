"""
Extracts clean, deduplicated GOST 2.106-96 Form 2 / Form 2a vector geometry
and static text labels from examples/template.pdf into a compact JSON file
consumed by WPF native vector renderer (VectorSheetCanvas).
"""
import json
import os
import sys

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, SCRIPT_DIR)
import export_pdf
import pymupdf


def _merge_intervals(intervals, tol=0.25):
    if not intervals:
        return []
    sorted_iv = sorted(intervals, key=lambda ab: (ab[0], ab[1]))
    merged = [list(sorted_iv[0])]
    for a, b in sorted_iv[1:]:
        if a <= merged[-1][1] + tol:
            if b > merged[-1][1]:
                merged[-1][1] = b
        else:
            merged.append([a, b])
    return merged


def extract_page_vectors(page):
    # Collect raw segments (x1, y1, x2, y2, kind)
    h_buckets = {}  # (kind, y_bucket) -> list of (x1, x2)
    v_buckets = {}  # (kind, x_bucket) -> list of (y1, y2)
    other_lines = []

    def add_seg(x1, y1, x2, y2, kind):
        if abs(x1 - x2) < 0.05 and abs(y1 - y2) < 0.05:
            return
        if abs(y1 - y2) <= 0.15:
            y = round((y1 + y2) * 0.5, 2)
            a, b = (x1, x2) if x1 <= x2 else (x2, x1)
            # Snap into existing bucket within 0.2 pt
            key = None
            for k in h_buckets:
                if k[0] == kind and abs(k[1] - y) <= 0.2:
                    key = k
                    break
            if key is None:
                key = (kind, y)
                h_buckets[key] = []
            h_buckets[key].append((a, b))
        elif abs(x1 - x2) <= 0.15:
            x = round((x1 + x2) * 0.5, 2)
            a, b = (y1, y2) if y1 <= y2 else (y2, y1)
            key = None
            for k in v_buckets:
                if k[0] == kind and abs(k[1] - x) <= 0.2:
                    key = k
                    break
            if key is None:
                key = (kind, x)
                v_buckets[key] = []
            v_buckets[key].append((a, b))
        else:
            other_lines.append([round(x1, 2), round(y1, 2), round(x2, 2), round(y2, 2), kind])

    for d in page.get_drawings():
        w = float(d["width"] or 0.28)
        kind = "thick" if w >= 1.0 else "thin"
        for it in d["items"]:
            op = it[0]
            if op == "l":
                p1, p2 = it[1], it[2]
                add_seg(p1.x, p1.y, p2.x, p2.y, kind)
            elif op == "qu":
                q = it[1]
                # Quad has ul, ur, ll, lr; draw 4 edges
                add_seg(q.ul.x, q.ul.y, q.ur.x, q.ur.y, kind)
                add_seg(q.ur.x, q.ur.y, q.lr.x, q.lr.y, kind)
                add_seg(q.lr.x, q.lr.y, q.ll.x, q.ll.y, kind)
                add_seg(q.ll.x, q.ll.y, q.ul.x, q.ul.y, kind)
            elif op == "re":
                r = it[1]
                add_seg(r.x0, r.y0, r.x1, r.y0, kind)
                add_seg(r.x1, r.y0, r.x1, r.y1, kind)
                add_seg(r.x1, r.y1, r.x0, r.y1, kind)
                add_seg(r.x0, r.y1, r.x0, r.y0, kind)

    # Thick lines override thin lines on identical coordinates, and we draw thin first then thick
    lines_thin = []
    lines_thick = []

    for (kind, y), ivs in sorted(h_buckets.items()):
        for a, b in _merge_intervals(ivs):
            seg = [round(a, 2), round(y, 2), round(b, 2), round(y, 2)]
            (lines_thick if kind == "thick" else lines_thin).append(seg)

    for (kind, x), ivs in sorted(v_buckets.items()):
        for a, b in _merge_intervals(ivs):
            seg = [round(x, 2), round(a, 2), round(x, 2), round(b, 2)]
            (lines_thick if kind == "thick" else lines_thin).append(seg)

    for x1, y1, x2, y2, kind in other_lines:
        (lines_thick if kind == "thick" else lines_thin).append([x1, y1, x2, y2])

    # Extract static labels (skip legacy SWR-PDM placeholder watermark)
    labels = []
    tdict = page.get_text("dict")
    for b in tdict["blocks"]:
        if b["type"] != 0:
            continue
        for ln in b["lines"]:
            txt = "".join(s["text"] for s in ln["spans"]).strip()
            if not txt:
                continue
            if "гр.исп" in txt or "Документ .." in txt:
                continue
            s0 = ln["spans"][0]
            dx, dy = ln["dir"]
            rotated = (abs(dx) < 0.5 and dy < -0.5)
            ox, oy = s0["origin"]
            sz = round(float(s0["size"]), 2)
            if txt == "Изм. Лист":
                labels.append({"text": "Изм.", "x": round(ox, 2), "y": round(oy, 2), "size": sz, "rotated": rotated})
                labels.append({"text": "Лист", "x": 79.0, "y": round(oy, 2), "size": sz, "rotated": rotated})
            else:
                labels.append({
                    "text": txt,
                    "x": round(ox, 2),
                    "y": round(oy, 2),
                    "size": sz,
                    "rotated": rotated,
                })

    return {
        "thin_lines": lines_thin,
        "thick_lines": lines_thick,
        "labels": labels,
    }


def main():
    eng = export_pdf.CanonicalTemplateEngine()
    doc = pymupdf.open(stream=eng._clean_template_bytes, filetype="pdf")
    p1 = doc[0]
    p2 = doc[1]

    out = {
        "schema": "swspec-vector-template-1.0",
        "standard": "GOST 2.106-96 / GOST 2.104-2006",
        "page_width_pt": round(float(p1.rect.width), 2),
        "page_height_pt": round(float(p1.rect.height), 2),
        "metrics": {
            "row_y0": eng.ROW_Y0,
            "row_h": eng.ROW_H,
            "baseline_offset": eng.BASELINE_OFFSET,
            "underline_offset": eng.UNDERLINE_OFFSET,
            "underline_width": eng.UNDERLINE_WIDTH,
            "sheet1_max_rows": 26,
            "sheet2_max_rows": 30,
            "sz_table": eng.SZ_TABLE,
            "sz_stamp_desig": eng.SZ_STAMP_DESIG,
            "sz_stamp_name": eng.SZ_STAMP_NAME,
            "sz_stamp_comp": eng.SZ_STAMP_COMP,
            "sz_stamp_small": eng.SZ_STAMP_SMALL,
            "cols": {
                "format": list(eng.COL_FORMAT),
                "zone": list(eng.COL_ZONE),
                "pos": list(eng.COL_POS),
                "desig": list(eng.COL_DESIG),
                "name": list(eng.COL_NAME),
                "qty": list(eng.COL_QTY),
                "note": list(eng.COL_NOTE),
            },
        },
        "page1": extract_page_vectors(p1),
        "page2": extract_page_vectors(p2),
    }

    out_path = os.path.abspath(
        os.path.join(SCRIPT_DIR, "..", "config", "templates", "gost_2_106_a4_vector.json")
    )
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    with open(out_path, "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=2)

    print(
        f"Wrote {out_path} ({os.path.getsize(out_path)} bytes): "
        f"P1 thin={len(out['page1']['thin_lines'])} thick={len(out['page1']['thick_lines'])} labels={len(out['page1']['labels'])} | "
        f"P2 thin={len(out['page2']['thin_lines'])} thick={len(out['page2']['thick_lines'])} labels={len(out['page2']['labels'])}"
    )


if __name__ == "__main__":
    main()

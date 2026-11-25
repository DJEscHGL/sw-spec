import sys
import os
import json
import math
import argparse
import pymupdf


def find_file(relative_paths):
    for p in relative_paths:
        if os.path.exists(p):
            return os.path.abspath(p)
    return None


def get_default_spec_data(lang_code="ru-RU", lang_dict=None):
    """Build default specification data from i18n JSON or canonical Russian fallback."""
    if lang_dict and "SampleData" in lang_dict:
        def _convert_item(item):
            fmt = item.get("Format", "") or ""
            zone = item.get("Zone", "") or ""
            pos = item.get("Pos", "") or ""
            desig = item.get("Designation", "") or ""
            name = item.get("Name", "") or ""
            qty = item.get("Qty", "") or ""
            note = item.get("Note", "") or ""
            if not any([fmt, zone, pos, desig, name, qty, note]):
                return {"type": "empty"}
            if not fmt and not zone and not pos and not desig and not qty and not note and name:
                return {"type": "section", "name": name}
            return {
                "type": "row",
                "format": fmt,
                "zone": zone,
                "pos": pos,
                "designation": desig,
                "name": name,
                "qty": qty,
                "note": note,
            }

        rows = [_convert_item(item) for item in lang_dict["SampleData"]]
        if lang_dict.get("SampleDataPage2"):
            while len(rows) < 26:
                rows.append({"type": "empty"})
            rows.extend(_convert_item(item) for item in lang_dict["SampleDataPage2"])

        stamp = lang_dict.get("Sheet", {}).get("Stamp", {})
        return {
            "document": {
                "designation": stamp.get("Designation", stamp.get("DocDesig", "АБВГ.301182.001")),
                "name": stamp.get("Name", stamp.get("DocName", "Спецификация")),
                "developer": stamp.get("DeveloperName", stamp.get("DevName", "")),
                "checker": stamp.get("CheckerName", stamp.get("ChkName", "")),
                "norm_checker": stamp.get("NormControlName", stamp.get("NormName", "")),
                "approver": stamp.get("ApproverName", stamp.get("ApprName", "")),
                "company": stamp.get("Organization", stamp.get("Company", "")),
            },
            "rows": rows,
        }

    return {
        "document": {
            "designation": "АБВГ.301182.001",
            "name": "Спецификация",
            "developer": "Разработчик",
            "checker": "Проверил",
            "norm_checker": "",
            "approver": "",
            "company": "",
        },
        "rows": [
            {"type": "section", "name": "Документация"},
            {"type": "empty"},
            {"type": "row", "format": "", "zone": "", "pos": "", "designation": "АБВГ.301182.001СБ", "name": "Сборочный чертеж", "qty": "", "note": ""},
            {"type": "empty"},
            {"type": "section", "name": "Сборочные единицы"},
            {"type": "empty"},
            {"type": "row", "format": "А4", "zone": "", "pos": "1", "designation": "АБВГ.301182.010", "name": "Рукоятка", "qty": "1", "note": ""},
            {"type": "empty"},
            {"type": "section", "name": "Детали"},
            {"type": "empty"},
            {"type": "row", "format": "А4", "zone": "", "pos": "2", "designation": "АБВГ.713141.001", "name": "Вилка наружная", "qty": "1", "note": ""},
            {"type": "row", "format": "А4", "zone": "", "pos": "3", "designation": "АБВГ.713141.002", "name": "Вилка внутренняя", "qty": "1", "note": ""},
            {"type": "row", "format": "БЧ", "zone": "", "pos": "4", "designation": "АБВГ.715112.003", "name": "Ось", "qty": "2", "note": ""},
            {"type": "row", "format": "А4", "zone": "", "pos": "5", "designation": "АБВГ.741212.004", "name": "Крестовина", "qty": "1", "note": ""},
            {"type": "row", "format": "А4", "zone": "", "pos": "6", "designation": "АБВГ.752311.005", "name": "Кронштейн", "qty": "1", "note": ""},
            {"type": "empty"},
            {"type": "section", "name": "Стандартные изделия"},
            {"type": "empty"},
            {"type": "row", "format": "", "zone": "", "pos": "7", "designation": "", "name": "Болт М8х25 ГОСТ 7805-70", "qty": "4", "note": ""},
            {"type": "row", "format": "", "zone": "", "pos": "8", "designation": "", "name": "Шайба 8 ГОСТ 11371-78", "qty": "4", "note": ""},
            {"type": "empty"},
            {"type": "section", "name": "Материалы"},
            {"type": "empty"},
            {"type": "row", "format": "", "zone": "", "pos": "9", "designation": "", "name": "Сталь 45 ГОСТ 1050-88", "qty": "", "note": "1.2 кг"},
        ],
    }


class CanonicalTemplateEngine:
    """
    Pre-cleans examples/template.pdf ONCE in memory (stripping orphan underlines & placeholder text
    while preserving 100% of CAD vector line art), enabling ~45 ms warm PDF/PNG generation.
    """

    # Exact canonical font sizes (pt) from template.pdf & Normal.spfdot Styles.bin
    SZ_TABLE = 13.52       # lfHeight = -13
    SZ_STAMP_DESIG = 30.15 # lfHeight = -29
    SZ_STAMP_NAME = 24.96  # lfHeight = -24
    SZ_STAMP_COMP = 15.60  # lfHeight = -15
    SZ_STAMP_SMALL = 11.44 # lfHeight = -11

    # Exact column bounds (pt) measured from template.pdf
    COL_FORMAT = (56.1, 73.0)
    COL_ZONE   = (73.0, 89.8)
    COL_POS    = (89.8, 112.2)
    COL_DESIG  = (112.2, 308.7)
    COL_NAME   = (308.7, 485.5)
    COL_QTY    = (485.5, 513.5)
    COL_NOTE   = (513.5, 575.3)

    # Exact row grid geometry (pt)
    ROW_Y0 = 56.3
    ROW_H = 22.52
    BASELINE_OFFSET = 16.04
    UNDERLINE_OFFSET = 2.19
    UNDERLINE_WIDTH = 0.90

    # Extra right-edge wrapping safety margin (~1 GOST Type A char before column border, on top of pad_right + italic overhang)
    WRAP_SAFETY_MARGIN_PT = 4.5

    def __init__(self):
        script_dir = os.path.dirname(os.path.abspath(__file__))
        self.project_root = os.path.abspath(os.path.join(script_dir, "..", ".."))

        template_candidates = [
            os.path.join(self.project_root, "examples", "template.pdf"),
            os.path.join(self.project_root, "old-soft", "template.pdf"),
            "examples/template.pdf",
            "../examples/template.pdf",
        ]
        self.template_path = find_file(template_candidates)
        if not self.template_path:
            raise FileNotFoundError("Canonical template.pdf not found in examples/ or old-soft/!")

        font_candidates = [
            os.path.join(self.project_root, "sw-spec", "src", "SWSpec.UI", "Fonts", "GOST-TypeA.ttf"),
            os.path.join(self.project_root, "sw-spec", "templates", "fonts", "GOST-TypeA.ttf"),
            "sw-spec/src/SWSpec.UI/Fonts/GOST-TypeA.ttf",
            "../src/SWSpec.UI/Fonts/GOST-TypeA.ttf",
        ]
        self.font_path = find_file(font_candidates)
        if not self.font_path:
            raise FileNotFoundError("GOST-TypeA.ttf font not found in sw-spec/!")

        self.gost_font = pymupdf.Font(fontfile=self.font_path)
        # Positive shear in PDF Y-up coordinates tilts glyphs RIGHT at 75 deg (15 deg italic)
        self.shear = math.tan(math.radians(15))
        self.m_italic = pymupdf.Matrix(1, 0, self.shear, 1, 0, 0)
        self.overhang_ratio = 0.64 * self.shear
        self._lang_cache = {}

        # Pre-clean both template pages ONCE into an in-memory PDF buffer
        self._clean_template_bytes = self._prepare_clean_template()

    def _prepare_clean_template(self):
        tmpl = pymupdf.open(self.template_path)

        # Clean Page 1 (Form 2)
        p1 = tmpl[0]
        orphan_found = False
        for d in p1.get_drawings():
            r = d["rect"]
            w = r.x1 - r.x0
            h = r.y1 - r.y0
            if 56.5 < r.y0 < 709.0 and r.x0 > 308.5 and r.x1 < 485.5 and w < 160.0 and h < 3.0:
                p1.add_redact_annot(
                    pymupdf.Rect(r.x0 - 0.5, r.y0 - 0.5, r.x1 + 0.5, r.y1 + 0.5),
                    fill=False,
                )
                orphan_found = True
        if orphan_found:
            p1.apply_redactions(images=0, graphics=1, text=0)

        p1.add_redact_annot(pymupdf.Rect(56.1, 56.3, 575.3, 709.4), fill=False)
        p1.add_redact_annot(pymupdf.Rect(380.0, 712.0, 574.0, 751.0), fill=False)
        p1.add_redact_annot(pymupdf.Rect(240.0, 753.0, 434.0, 821.0), fill=False)
        p1.add_redact_annot(pymupdf.Rect(478.0, 766.5, 574.0, 779.5), fill=False)
        p1.apply_redactions(images=0, graphics=0)

        # Clean Page 2 (Form 2a) while preserving static 'Лист' label (y=785.0..796.4)
        p2 = tmpl[1]
        p2.add_redact_annot(pymupdf.Rect(56.1, 56.3, 575.3, 779.5), fill=False)
        p2.add_redact_annot(pymupdf.Rect(350.0, 783.0, 546.5, 821.0), fill=False)
        p2.add_redact_annot(pymupdf.Rect(548.0, 798.0, 574.5, 821.0), fill=False)
        p2.apply_redactions(images=0, graphics=0)

        clean_bytes = tmpl.tobytes()
        tmpl.close()
        return clean_bytes

    def load_lang(self, lang_code):
        if lang_code in self._lang_cache:
            return self._lang_cache[lang_code]
        i18n_candidates = [
            os.path.join(self.project_root, "sw-spec", "config", "i18n", f"{lang_code}.json"),
            f"sw-spec/config/i18n/{lang_code}.json",
        ]
        i18n_path = find_file(i18n_candidates)
        lang_dict = None
        if i18n_path:
            with open(i18n_path, "r", encoding="utf-8") as f:
                lang_dict = json.load(f)
        self._lang_cache[lang_code] = lang_dict
        return lang_dict

    def _draw_italic(self, page, text, x, y, size):
        page.insert_text(
            pymupdf.Point(x, y),
            text,
            fontname="gost",
            fontsize=size,
            morph=(pymupdf.Point(x, y), self.m_italic),
        )

    def _draw_centered(self, page, text, col_range, y, size=None, pad=1.5):
        if size is None:
            size = self.SZ_TABLE
        col_w = col_range[1] - col_range[0]
        sz = size
        t_len = self.gost_font.text_length(text, fontsize=sz)
        avail = col_w - 2.0 * pad
        total_visual_w = t_len + sz * self.overhang_ratio
        if total_visual_w > avail and total_visual_w > 0:
            sz = max(8.5, sz * (avail / total_visual_w))
            t_len = self.gost_font.text_length(text, fontsize=sz)
        cx = (col_range[0] + col_range[1] - t_len) / 2.0
        if col_w < 25.0:
            cx = max(col_range[0] + 1.0, cx - (sz * self.overhang_ratio) * 0.4)
        self._draw_italic(page, text, cx, y, sz)
        return cx, t_len, sz

    def _draw_left(self, page, text, col_range, y, size=None, pad_left=3.1, pad_right=2.5, allow_shrink=False):
        if size is None:
            size = self.SZ_TABLE
        avail = (col_range[1] - col_range[0]) - pad_left - pad_right
        sz = size
        t_len = self.gost_font.text_length(text, fontsize=sz)
        if allow_shrink and (t_len + sz * self.overhang_ratio) > avail and t_len > 0:
            sz = max(8.5, sz * (avail / (t_len + sz * self.overhang_ratio)))
            t_len = self.gost_font.text_length(text, fontsize=sz)
        x = col_range[0] + pad_left
        self._draw_italic(page, text, x, y, sz)
        return x, t_len, sz

    def _draw_right(self, page, text, col_range, y, size=None, pad_left=3.0, pad_right=3.1):
        if size is None:
            size = self.SZ_TABLE
        avail = (col_range[1] - col_range[0]) - pad_left - pad_right
        sz = size
        t_len = self.gost_font.text_length(text, fontsize=sz)
        overhang = sz * self.overhang_ratio
        if (t_len + overhang) > avail and t_len > 0:
            sz = max(8.5, sz * (avail / (t_len + overhang)))
            t_len = self.gost_font.text_length(text, fontsize=sz)
            overhang = sz * self.overhang_ratio
        x = col_range[1] - pad_right - t_len - (overhang * 0.75)
        self._draw_italic(page, text, x, y, sz)
        return x, t_len, sz

    def _effective_wrap_width(self, col_range, pad_left=3.1, pad_right=2.5, size=None):
        if size is None:
            size = self.SZ_TABLE
        col_w = col_range[1] - col_range[0]
        overhang = size * self.overhang_ratio
        return max(12.0, col_w - pad_left - pad_right - overhang - self.WRAP_SAFETY_MARGIN_PT)

    def _find_max_fitting_length(self, text, max_width_pt, size):
        lo = 1
        hi = len(text)
        best = 1
        while lo <= hi:
            mid = (lo + hi) // 2
            if self.gost_font.text_length(text[:mid], fontsize=size) <= max_width_pt:
                best = mid
                lo = mid + 1
            else:
                hi = mid - 1
        return best

    def _split_oversized_word(self, word, max_width_pt, size, output):
        start = 0
        tail = ""
        while start < len(word):
            remaining = word[start:]
            if self.gost_font.text_length(remaining, fontsize=size) <= max_width_pt:
                tail = remaining
                break
            fit_len = max(1, self._find_max_fitting_length(remaining, max_width_pt, size))
            split_idx = -1
            for i in range(fit_len - 1, 0, -1):
                if remaining[i] in ("-", "/", "\\", "."):
                    split_idx = i + 1
                    break
            take = split_idx if split_idx > 0 else fit_len
            output.append(remaining[:take])
            start += take
        return tail

    def _wrap_text(self, text, col_range, pad_left=3.1, pad_right=2.5, size=None):
        if size is None:
            size = self.SZ_TABLE
        raw = str(text or "")
        if not raw:
            return [""]

        max_width_pt = self._effective_wrap_width(col_range, pad_left=pad_left, pad_right=pad_right, size=size)
        normalized = raw.replace("\r\n", "\n").replace("\r", "\n")
        literal_hash = "\uE001"
        processed = normalized.replace("##", literal_hash).replace("#", "\u00A0")
        forced_segments = processed.replace("|", "\n").split("\n")

        lines = []
        for seg in forced_segments:
            trimmed = seg.strip()
            if not trimmed:
                if len(forced_segments) > 1:
                    lines.append("")
                continue
            words = [w for w in trimmed.split(" ") if w]
            cur = ""
            for w in words:
                if not cur:
                    if self.gost_font.text_length(w, fontsize=size) <= max_width_pt:
                        cur = w
                    else:
                        cur = self._split_oversized_word(w, max_width_pt, size, lines)
                else:
                    candidate = f"{cur} {w}"
                    if self.gost_font.text_length(candidate, fontsize=size) <= max_width_pt:
                        cur = candidate
                    else:
                        lines.append(cur)
                        if self.gost_font.text_length(w, fontsize=size) <= max_width_pt:
                            cur = w
                        else:
                            cur = self._split_oversized_word(w, max_width_pt, size, lines)
            if cur:
                lines.append(cur)

        if not lines:
            return [""]
        return [ln.replace("\u00A0", " ").replace(literal_hash, "#") for ln in lines]

    def _expand_wrapped_rows(self, rows):
        expanded = []
        for r in rows:
            rtype = r.get("type", "row")
            if rtype != "row":
                expanded.append(r)
                continue

            desig = str(r.get("designation", "") or "")
            name = str(r.get("name", "") or "")
            note = str(r.get("note", "") or "")

            desig_lines = self._wrap_text(desig, self.COL_DESIG, pad_left=3.1, pad_right=2.5)
            name_lines = self._wrap_text(name, self.COL_NAME, pad_left=3.1, pad_right=2.5)
            note_lines = self._wrap_text(note, self.COL_NOTE, pad_left=2.5, pad_right=2.5)

            max_lines = max(len(desig_lines), len(name_lines), len(note_lines))
            if max_lines <= 1:
                row_copy = dict(r)
                row_copy["designation"] = desig_lines[0]
                row_copy["name"] = name_lines[0]
                row_copy["note"] = note_lines[0]
                expanded.append(row_copy)
                continue

            head = dict(r)
            head["designation"] = desig_lines[0]
            head["name"] = name_lines[0]
            head["note"] = note_lines[0]
            expanded.append(head)

            for i in range(1, max_lines):
                expanded.append({
                    "type": "row",
                    "kind": "WrappedContinuation",
                    "section": r.get("section", ""),
                    "format": "",
                    "zone": "",
                    "pos": "",
                    "designation": desig_lines[i] if i < len(desig_lines) else "",
                    "name": name_lines[i] if i < len(name_lines) else "",
                    "qty": "",
                    "note": note_lines[i] if i < len(note_lines) else "",
                })
        return expanded

    def _populate_rows(self, page, rows, max_rows):
        for idx, r in enumerate(rows[:max_rows]):
            y_base = self.ROW_Y0 + idx * self.ROW_H + self.BASELINE_OFFSET
            rtype = r.get("type", "row")
            if rtype == "empty":
                continue
            elif rtype == "section":
                title = str(r.get("name", "") or "")
                if not title:
                    continue
                cx, t_len, _ = self._draw_centered(page, title, self.COL_NAME, y_base, size=self.SZ_TABLE, pad=2.0)
                y_ul = y_base + self.UNDERLINE_OFFSET
                page.draw_line(
                    pymupdf.Point(cx, y_ul),
                    pymupdf.Point(cx + t_len, y_ul),
                    color=(0, 0, 0),
                    width=self.UNDERLINE_WIDTH,
                )
            elif rtype == "row":
                fmt = str(r.get("format", "") or "")
                zone = str(r.get("zone", "") or "")
                pos = str(r.get("pos", "") or "")
                desig = str(r.get("designation", "") or "")
                name = str(r.get("name", "") or "")
                qty = str(r.get("qty", "") or "")
                note = str(r.get("note", "") or "")

                if fmt:
                    self._draw_centered(page, fmt, self.COL_FORMAT, y_base, size=self.SZ_TABLE, pad=1.0)
                if zone:
                    self._draw_centered(page, zone, self.COL_ZONE, y_base, size=self.SZ_TABLE, pad=1.0)
                if pos:
                    self._draw_centered(page, pos, self.COL_POS, y_base, size=self.SZ_TABLE, pad=1.0)
                if desig:
                    self._draw_left(page, desig, self.COL_DESIG, y_base, size=self.SZ_TABLE, pad_left=3.1, pad_right=2.5)
                if name:
                    self._draw_left(page, name, self.COL_NAME, y_base, size=self.SZ_TABLE, pad_left=3.1, pad_right=2.5)
                if qty:
                    self._draw_centered(page, qty, self.COL_QTY, y_base, size=self.SZ_TABLE, pad=1.0)
                if note:
                    self._draw_left(page, note, self.COL_NOTE, y_base, size=self.SZ_TABLE, pad_left=2.5, pad_right=2.5)

    def build(self, output_path=None, lang_code="ru-RU", data_path=None, render_dir=None, dpi=300, target_width=None):
        spec_data = None
        if data_path and os.path.exists(data_path):
            with open(data_path, "r", encoding="utf-8") as f:
                spec_data = json.load(f)
        if not spec_data:
            spec_data = get_default_spec_data(lang_code, self.load_lang(lang_code))

        # Exact usable grid row counts from examples/template.pdf:
        # Sheet 1 (Form 2): 26 full rows (y=56.3..641.9, above supplementary stamp box)
        # Sheet 2+ (Form 2a): 30 full rows (y=56.3..732.0, above bottom gap & small stamp)
        all_rows = self._expand_wrapped_rows(spec_data.get("rows", []))
        sheet1_rows = all_rows[:26]
        remaining_rows = all_rows[26:]

        subsequent_pages_rows = []
        while remaining_rows:
            subsequent_pages_rows.append(remaining_rows[:30])
            remaining_rows = remaining_rows[30:]

        min_pages = int(spec_data.get("min_pages", 1))
        while (1 + len(subsequent_pages_rows)) < min_pages:
            subsequent_pages_rows.append([])

        total_sheets = 1 + len(subsequent_pages_rows)
        doc_info = spec_data.get("document", {})
        doc_desig = str(doc_info.get("designation", "АБВГ.301182.001") or "")
        doc_name = str(doc_info.get("name", "Спецификация") or "")
        doc_dev = str(doc_info.get("developer", "") or "")
        doc_check = str(doc_info.get("checker", "") or "")
        doc_tech = str(doc_info.get("tech_checker", "") or "")
        doc_norm = str(doc_info.get("norm_checker", "") or "")
        doc_appr = str(doc_info.get("approver", "") or "")
        doc_comp = str(doc_info.get("company", "") or "")
        doc_lit1 = str(doc_info.get("letter1", "") or "")
        doc_lit2 = str(doc_info.get("letter2", "") or "")
        doc_lit3 = str(doc_info.get("letter3", "") or "")

        # Instant clone from pre-cleaned in-memory PDF buffer (0 redactions!)
        clean_doc = pymupdf.open("pdf", self._clean_template_bytes)
        out_doc = pymupdf.open()

        # SHEET 1 (Form 2)
        out_doc.insert_pdf(clean_doc, from_page=0, to_page=0)
        page1 = out_doc[0]
        page1.insert_font(fontname="gost", fontfile=self.font_path)
        self._populate_rows(page1, sheet1_rows, max_rows=26)

        if doc_desig:
            self._draw_right(page1, doc_desig, (238.5, 575.3), 741.36, size=self.SZ_STAMP_DESIG, pad_right=3.1)
        if doc_name:
            self._draw_centered(page1, doc_name, (238.5, 434.9), 795.78, size=self.SZ_STAMP_NAME, pad=4.0)
        if doc_comp:
            self._draw_centered(page1, doc_comp, (434.9, 575.3), 805.0, size=self.SZ_STAMP_COMP, pad=3.0)

        if doc_dev:
            self._draw_left(page1, doc_dev, (103.8, 168.4), 762.84, size=self.SZ_STAMP_SMALL, pad_left=3.0, allow_shrink=True)
        if doc_check:
            self._draw_left(page1, doc_check, (103.8, 168.4), 776.88, size=self.SZ_STAMP_SMALL, pad_left=3.0, allow_shrink=True)
        if doc_tech:
            self._draw_left(page1, doc_tech, (103.8, 168.4), 790.98, size=self.SZ_STAMP_SMALL, pad_left=3.0, allow_shrink=True)
        if doc_norm:
            self._draw_left(page1, doc_norm, (103.8, 168.4), 805.08, size=self.SZ_STAMP_SMALL, pad_left=3.0, allow_shrink=True)
        if doc_appr:
            self._draw_left(page1, doc_appr, (103.8, 168.4), 819.12, size=self.SZ_STAMP_SMALL, pad_left=3.0, allow_shrink=True)

        if doc_lit1:
            self._draw_centered(page1, doc_lit1, (434.9, 449.0), 776.88, size=self.SZ_STAMP_SMALL, pad=0.5)
        if doc_lit2:
            self._draw_centered(page1, doc_lit2, (449.0, 463.0), 776.88, size=self.SZ_STAMP_SMALL, pad=0.5)
        if doc_lit3:
            self._draw_centered(page1, doc_lit3, (463.0, 477.0), 776.88, size=self.SZ_STAMP_SMALL, pad=0.5)

        self._draw_centered(page1, "1", (477.0, 519.2), 776.88, size=self.SZ_STAMP_SMALL)
        self._draw_centered(page1, str(total_sheets), (519.2, 575.3), 776.88, size=self.SZ_STAMP_SMALL)

        # SUBSEQUENT SHEETS (Form 2a)
        for page_idx, page_rows in enumerate(subsequent_pages_rows):
            sheet_num = page_idx + 2
            out_doc.insert_pdf(clean_doc, from_page=1, to_page=1)
            page_n = out_doc[-1]
            page_n.insert_font(fontname="gost", fontfile=self.font_path)
            self._populate_rows(page_n, page_rows, max_rows=30)

            if doc_desig:
                self._draw_right(page_n, doc_desig, (238.5, 547.2), 811.74, size=self.SZ_STAMP_DESIG, pad_right=3.0)
            self._draw_centered(page_n, str(sheet_num), (547.2, 575.3), 814.92, size=self.SZ_STAMP_SMALL)

        if output_path:
            abs_out = os.path.abspath(output_path)
            os.makedirs(os.path.dirname(abs_out), exist_ok=True)
            # Write bytes via Python native file I/O so Unicode/Cyrillic paths work 100% reliably on Windows
            pdf_bytes = out_doc.tobytes(deflate=True)
            with open(abs_out, "wb") as f:
                f.write(pdf_bytes)

        rendered_files = []
        if render_dir:
            os.makedirs(render_dir, exist_ok=True)
            pil_img_mod = None
            pil_flt_mod = None
            if target_width and int(target_width) >= 200:
                try:
                    from PIL import Image as _PilImage, ImageFilter as _PilFilter
                    pil_img_mod = _PilImage
                    pil_flt_mod = _PilFilter
                except Exception:
                    pil_img_mod = None

            # Subtle ink-contrast LUT: keeps pure white 255 untouched while deepening pale gray anti-aliased thin CAD hairlines
            cad_lut = [
                255 if v >= 248 else max(0, int(round(v - (255 - v) * 0.22)))
                for v in range(256)
            ] * 3

            for i in range(len(out_doc)):
                page = out_doc[i]
                png_path = os.path.join(render_dir, f"page_{i+1}.png")
                if pil_img_mod is not None and target_width:
                    tw = max(300, min(3200, int(target_width)))
                    aspect = page.rect.height / page.rect.width
                    th = max(400, int(round(tw * aspect)))
                    # 2x vector supersampling -> Lanczos exact physical-pixel downsample -> CAD stroke crispness
                    ss_scale = (tw * 2.0) / page.rect.width
                    pix = page.get_pixmap(matrix=pymupdf.Matrix(ss_scale, ss_scale), alpha=False)
                    im = pil_img_mod.frombytes("RGB", (pix.width, pix.height), pix.samples)
                    im = im.resize((tw, th), pil_img_mod.Resampling.LANCZOS)
                    im = im.filter(pil_flt_mod.UnsharpMask(radius=0.75, percent=85, threshold=8))
                    im = im.point(cad_lut)
                    im.save(png_path, format="PNG", compress_level=1)
                else:
                    pix = page.get_pixmap(dpi=dpi, alpha=False)
                    pix.save(png_path)
                rendered_files.append(png_path)

        page_count = len(out_doc)
        out_doc.close()
        clean_doc.close()
        return page_count, rendered_files


_GLOBAL_ENGINE = None


def get_engine():
    global _GLOBAL_ENGINE
    if _GLOBAL_ENGINE is None:
        _GLOBAL_ENGINE = CanonicalTemplateEngine()
    return _GLOBAL_ENGINE


def build_pdf(output_path=None, lang_code="ru-RU", data_path=None, render_dir=None, dpi=200, target_width=None):
    engine = get_engine()
    page_count, rendered_files = engine.build(
        output_path=output_path,
        lang_code=lang_code,
        data_path=data_path,
        render_dir=render_dir,
        dpi=dpi,
        target_width=target_width,
    )
    if render_dir and not output_path:
        print(json.dumps({"status": "ok", "pages": page_count, "files": rendered_files}, ensure_ascii=True))
    elif output_path:
        print(f"SUCCESS: PDF specification generated at {output_path} ({page_count} page(s))")
    return page_count


def run_daemon():
    """
    Persistent warm stdin/stdout JSON-line worker.
    Pre-cleans template.pdf once on startup; handles each render/export request in ~45 ms.
    """
    try:
        sys.stdin.reconfigure(encoding="utf-8", errors="replace")
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass
    engine = get_engine()
    # Signal readiness to parent process
    sys.stdout.write(json.dumps({"status": "ready"}, ensure_ascii=True) + "\n")
    sys.stdout.flush()

    for raw_line in sys.stdin:
        line = raw_line.strip()
        if not line:
            continue
        try:
            req = json.loads(line)
            cmd = req.get("cmd", "render")
            if cmd == "exit":
                sys.stdout.write(json.dumps({"status": "bye"}, ensure_ascii=True) + "\n")
                sys.stdout.flush()
                break
            pages, files = engine.build(
                output_path=req.get("out"),
                lang_code=req.get("lang", "ru-RU"),
                data_path=req.get("data"),
                render_dir=req.get("render_dir"),
                dpi=int(req.get("dpi", 150)),
                target_width=req.get("target_width"),
            )
            resp = {"status": "ok", "pages": pages, "files": files}
        except Exception as e:
            resp = {"status": "error", "message": str(e)}
        sys.stdout.write(json.dumps(resp, ensure_ascii=True) + "\n")
        sys.stdout.flush()


def main():
    if len(sys.argv) >= 2 and sys.argv[1] == "--daemon":
        run_daemon()
        return

    if len(sys.argv) >= 2 and not sys.argv[1].startswith("-"):
        out_file = sys.argv[1]
        lang = sys.argv[2] if len(sys.argv) > 2 else "ru-RU"
        data_file = sys.argv[3] if len(sys.argv) > 3 else None
        build_pdf(output_path=out_file, lang_code=lang, data_path=data_file)
        return

    parser = argparse.ArgumentParser(description="Canonical GOST 2.106 PDF & Preview Renderer")
    parser.add_argument("--daemon", action="store_true", help="Run as persistent warm stdin/stdout worker")
    parser.add_argument("--out", default=None, help="Output PDF path")
    parser.add_argument("--lang", default="ru-RU", help="Language code (ru-RU / en-US)")
    parser.add_argument("--data", default=None, help="Path to specification JSON data")
    parser.add_argument("--render-dir", default=None, help="Directory to render PNG pages for preview")
    parser.add_argument("--dpi", type=int, default=150, help="Render DPI for PNG preview (default 150)")
    parser.add_argument("--target-width", type=int, default=None, help="Exact physical pixel width for 2x supersampled Lanczos preview")
    args = parser.parse_args()

    if args.daemon:
        run_daemon()
        return

    if not args.out and not args.render_dir:
        parser.print_help()
        sys.exit(1)

    build_pdf(
        output_path=args.out,
        lang_code=args.lang,
        data_path=args.data,
        render_dir=args.render_dir,
        dpi=args.dpi,
        target_width=args.target_width,
    )


if __name__ == "__main__":
    try:
        main()
    except Exception as e:
        print(f"ERROR: {e}", file=sys.stderr)
        sys.exit(1)

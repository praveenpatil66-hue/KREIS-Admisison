# Makes the blank Excel formats in src/KreisAdmission.Web/wwwroot/formats (made-up example rows only).
# Usage: python3 tools/make_formats.py src/KreisAdmission.Web/wwwroot/formats   (needs openpyxl)
import sys
from openpyxl import Workbook
from openpyxl.styles import Font, PatternFill, Alignment, Border, Side
from openpyxl.worksheet.datavalidation import DataValidation
from openpyxl.utils import get_column_letter
OUT = sys.argv[1]
HEAD = PatternFill("solid", fgColor="1F3D33"); HF = Font(bold=True, color="FFFFFF")
REQ = PatternFill("solid", fgColor="E9A71F"); EX = Font(italic=True, color="555555")
thin = Side(style="thin", color="BBBBBB")

def sheet(ws, headers, required, rows, widths, validations=()):
    for i, h in enumerate(headers, 1):
        c = ws.cell(row=1, column=i, value=h)
        c.font = Font(bold=True, color="1F3D33" if h in required else "FFFFFF")
        c.fill = REQ if h in required else HEAD
        c.alignment = Alignment(wrap_text=True, vertical="center")
        c.border = Border(bottom=thin)
        ws.column_dimensions[get_column_letter(i)].width = widths.get(h, 16)
    ws.row_dimensions[1].height = 34
    for r in rows:
        ws.append(r)
    for row in ws.iter_rows(min_row=2, max_row=1 + len(rows)):
        for c in row: c.font = EX
    ws.freeze_panes = "A2"
    for col, values, prompt in validations:
        dv = DataValidation(type="list", formula1='"' + ",".join(values) + '"', allow_blank=True,
                            showErrorMessage=True, errorTitle="Not allowed", error="Choose a value from the list.",
                            showInputMessage=True, promptTitle=col, prompt=prompt)
        ws.add_data_validation(dv)
        idx = headers.index(col) + 1
        L = get_column_letter(idx); dv.add(f"{L}2:{L}100000")

def notes(wb, title, lines):
    ws = wb.create_sheet("HOW TO FILL")
    ws.column_dimensions["A"].width = 120
    ws["A1"] = title; ws["A1"].font = Font(bold=True, size=14, color="1F3D33")
    for i, l in enumerate(lines, 3):
        ws.cell(row=i, column=1, value=l).alignment = Alignment(wrap_text=True)
        if l.startswith("•") is False and l and l == l.upper(): ws.cell(row=i, column=1).font = Font(bold=True)

CATS = ["2A", "2B", "3A", "3B", "C1", "GM", "ST", "SC-A", "SC-B", "SC-C"]
COMMON = [
    "The grey example rows are MADE UP. Delete them before you upload your real list.",
    "Orange headers must be filled for every row. Dark headers are optional or recommended.",
    "Keep the header names as they are. Extra columns are ignored. Do not merge cells.",
    "Dates: dd-mm-yyyy (for example 14-06-2016).",
    "The website checks every row before saving and lists problems with row numbers. Nothing is saved until the file is clean.",
]

# ---------- 1. Seat matrix ----------
wb = Workbook(); ws = wb.active; ws.title = "SEATS"
seat_h = ["SL_NO", "SCHOOL CODE", "STUDENT CATEGORY", "SC INTERNAL RESERVATION", "GENDER", "SEATS (SPL/ REGULAR)", "LOCAL/ NON LOCAL", "ALLOTTED CATEGORY", "SCHOOL CATEGORY", "SCHOOL TYPE"]
seats = [  # school, cat, sc, g, grp, loc, type
 (901, "2A", "", "M", "_REG_", "L", "CO-EDU"), (901, "2A", "", "F", "_REG_", "N", "CO-EDU"), (901, "SC", "A", "F", "_REG_", "L", "CO-EDU"),
 (901, "ST", "", "M", "A", "L", "CO-EDU"), (901, "GM", "", "F", "C", "N", "CO-EDU"), (901, "C1", "", "M", "_REG_", "L", "CO-EDU"),
 (902, "3B", "", "F", "_REG_", "L", "GIRLS"), (902, "SC", "B", "F", "_REG_", "N", "GIRLS"), (902, "SC", "C", "F", "C", "L", "GIRLS"), (902, "2A", "", "F", "D", "N", "GIRLS"),
]
rows = []; n = {}
for s, cat, sc, g, grp, loc, typ in seats:
    n[s] = n.get(s, 0) + 1
    code = f"{cat}{sc}{g}{grp}{loc}"
    rows.append([n[s], s, cat, sc, g, grp, loc, code, "GM", typ])
sheet(ws, seat_h, set(seat_h[:8]), rows, {"SC INTERNAL RESERVATION": 14, "SEATS (SPL/ REGULAR)": 14, "LOCAL/ NON LOCAL": 11, "ALLOTTED CATEGORY": 16},
      [("GENDER", ["F", "M"], "F = girls' seat, M = boys' seat"), ("LOCAL/ NON LOCAL", ["L", "N"], "L = local (school's taluk), N = non-local"),
       ("SEATS (SPL/ REGULAR)", ["_REG_", "A", "B", "C", "D", "E"], "_REG_ = regular seat; A to E = special group"),
       ("STUDENT CATEGORY", ["2A", "2B", "3A", "3B", "C1", "GM", "SC", "ST"], "Seat category"),
       ("SC INTERNAL RESERVATION", ["A", "B", "C"], "Only for SC seats: A, B or C. Leave empty for others."),
       ("SCHOOL TYPE", ["CO-EDU", "GIRLS", "BOYS"], "")])
ab = wb.create_sheet("ABSTRACT")
ab_h = ["SL NO", "SCHOOL CODE", "SCHOOL NAME", "DISTRICT", "TALUK", "SCHOOL CATEGORY", "SCHOOL TYPE", "TOTAL SEATS"]
sheet(ab, ab_h, {"SCHOOL CODE", "SCHOOL NAME", "DISTRICT", "TALUK", "TOTAL SEATS"},
      [[1, 901, "SAMPLE SCHOOL MUDHOL", "BAGALKOTE", "MUDHOL", "GM", "MDRS", 6], [2, 902, "SAMPLE GIRLS SCHOOL BILAGI", "BAGALKOTE", "BILAGI", "GM", "MDRS", 4]],
      {"SCHOOL NAME": 32})
notes(wb, "Seat matrix: how to fill  /  ಸೀಟು ಮ್ಯಾಟ್ರಿಕ್ಸ್ ಭರ್ತಿ ಮಾಡುವ ವಿಧಾನ", COMMON + ["",
 "SHEET SEATS: one row per seat.",
 "• SL_NO: seat number inside the school (1, 2, 3 …), not repeated in a school.",
 "• STUDENT CATEGORY: 2A, 2B, 3A, 3B, C1 (Category-1), GM, SC or ST. For SC seats also fill SC INTERNAL RESERVATION with A, B or C.",
 "• GENDER: F (girls) or M (boys). A girls' school has only F seats, a boys' school only M seats.",
 "• SEATS (SPL/ REGULAR): _REG_ for a regular seat, or A, B, C, D, E for a special-group seat.",
 "• LOCAL/ NON LOCAL: L (for children of the school's taluk) or N (any taluk of the district).",
 "• ALLOTTED CATEGORY: the seat tag, written as category + SC group + gender + group + locality, e.g. 2AM_REG_L, SCAF_REG_L, STMAL, GMFCN. It must agree with the other columns.",
 "",
 "SHEET ABSTRACT: one row per school.",
 "• TOTAL SEATS must equal the number of rows of that school in the SEATS sheet.",
 "• TALUK decides who is 'local' for the school.",
 "",
 "Upload: Administration → Seat matrix. Excel only."])
wb.save(f"{OUT}/1-seat-matrix-format.xlsx")

# ---------- 2. KEA list ----------
wb = Workbook(); ws = wb.active; ws.title = "KEA LIST"
kea_h = ["APPLICATION NO", "MARKS", "STUDENT NAME", "GENDER", "CATEGORY", "DISTRICT", "TALUK", "OPTION 1", "OPTION 2", "OPTION 3",
         "DATE OF BIRTH", "SPECIAL CATEGORY", "PARENT MOBILE"]
kea = [
 ["KEA27900001", 92, "SAMPLE STUDENT ONE", "M", "2A", "BAGALKOTE", "MUDHOL", 901, None, None, "14-06-2016", "", "9000000001"],
 ["KEA27900002", 90, "SAMPLE STUDENT TWO", "F", "SC-A", "BAGALKOTE", "MUDHOL", 901, 902, None, "02-03-2016", "", "9000000002"],
 ["KEA27900003", 88, "SAMPLE STUDENT THREE", "F", "3B", "BAGALKOTE", "BILAGI", 902, 901, None, "21-11-2015", "", "9000000003"],
 ["KEA27900004", 88, "SAMPLE STUDENT FOUR", "F", "SC-C", "BAGALKOTE", "BILAGI", 902, None, None, "09-08-2016", "C2", "9000000004"],
 ["KEA27900005", 81, "SAMPLE STUDENT FIVE", "M", "C1", "BAGALKOTE", "MUDHOL", 901, None, None, "30-01-2016", "", "9000000005"],
]
sheet(ws, kea_h, set(kea_h[:8]), kea, {"STUDENT NAME": 26, "APPLICATION NO": 16, "SPECIAL CATEGORY": 14, "DATE OF BIRTH": 14},
      [("GENDER", ["M", "F"], "M = boy, F = girl"), ("CATEGORY", CATS, "Child's category; SC children as SC-A, SC-B or SC-C")])
notes(wb, "KEA list (regular and special): how to fill  /  KEA ಪಟ್ಟಿ ಭರ್ತಿ ಮಾಡುವ ವಿಧಾನ", COMMON + ["",
 "One row per child who wrote the KEA exam: regular and special-category children in the same file.",
 "• MARKS: the child's KEA marks. The website ranks each district's children by marks, highest first.",
 "  Equal marks: the older child first (DATE OF BIRTH), then the lower application number. This tie rule is provisional until KREIS decides.",
 "  If KEA gives a rank instead, add a RANK column and fill it for every child; it is then used as given.",
 "• CATEGORY: 2A, 2B, 3A, 3B, C1, GM, ST, SC-A, SC-B or SC-C. (IIA, IIIB, CAT-1 are also understood.)",
 "• DISTRICT and TALUK: where the child lives. TALUK decides local seats.",
 "• OPTION 1, OPTION 2, …: school codes in the child's order of preference. Add OPTION 4, OPTION 5 … columns as needed.",
 "  All options must be schools of the child's own district. Instead of option columns you may use one OPTIONS column: 901, 902.",
 "• SPECIAL CATEGORY: only for a child who claims a special group, e.g. C2 or C2, D1 (codes A1 … E…, as in the GO).",
 "  Such a child first tries regular seats in all their options; if none is free, they get a seat of their special group.",
 "• DATE OF BIRTH: needed to settle equal marks. PARENT MOBILE: 10 digits, for the SMS to parents.",
 "",
 "Upload: Administration → KEA students. Excel or CSV."])
wb.save(f"{OUT}/2-kea-list-format.xlsx")

# ---------- 3. Special register ----------
wb = Workbook(); ws = wb.active; ws.title = "SPECIAL REGISTER"
sp_h = ["APPLICATION NO", "RECEIVED ON", "STUDENT NAME", "GENDER", "CATEGORY", "SPECIAL CATEGORY", "DISTRICT", "TALUK", "DOCUMENTS VERIFIED",
        "OPTION 1", "OPTION 2", "KEA APPLICATION NO", "PARENT MOBILE", "DATE OF BIRTH"]
sp = [
 ["SPL-BGK-0001", "05-05-2027 10:42", "SAMPLE STUDENT FOUR", "F", "SC-C", "C2", "BAGALKOTE", "BILAGI", "Y", 902, None, "KEA27900004", "9000000004", "09-08-2016"],
 ["SPL-BGK-0002", "05-05-2027 11:15", "SAMPLE STUDENT SIX", "M", "ST", "A6", "BAGALKOTE", "MUDHOL", "Y", 901, None, "", "9000000006", "12-12-2015"],
 ["SPL-BGK-0003", "06-05-2027 09:05", "SAMPLE STUDENT SEVEN", "F", "GM", "C1, D1", "BAGALKOTE", "MUDHOL", "Y", 901, 902, "", "9000000007", "17-04-2016"],
 ["SPL-BGK-0004", "06-05-2027 12:30", "SAMPLE STUDENT EIGHT", "F", "2A", "D1", "BAGALKOTE", "BILAGI", "N", 902, None, "", "9000000008", "03-09-2016"],
]
sheet(ws, sp_h, set(sp_h[:11]) - {"OPTION 2"}, sp, {"STUDENT NAME": 26, "RECEIVED ON": 18, "APPLICATION NO": 16, "DOCUMENTS VERIFIED": 12, "KEA APPLICATION NO": 16},
      [("GENDER", ["M", "F"], "M = boy, F = girl"), ("CATEGORY", CATS, "Child's category"), ("DOCUMENTS VERIFIED", ["Y", "N"], "Y = documents checked; only Y takes part")])
notes(wb, "Special-category register: how to fill  /  ವಿಶೇಷ ವರ್ಗದ ನೋಂದಣಿ ಭರ್ತಿ ಮಾಡುವ ವಿಧಾನ", COMMON + ["",
 "One row per special-category application (groups A to E), whether or not the child wrote the KEA exam.",
 "• RECEIVED ON: date AND time the application was received, dd-mm-yyyy hh:mm. Children who did not write the exam are taken in this order.",
 "• SPECIAL CATEGORY: the claimed sub-categories, e.g. C2 or C1, D1 (a child may claim more than one).",
 "• DOCUMENTS VERIFIED: Y once the committee has checked the certificates; N otherwise. Only Y takes part in allotment.",
 "• KEA APPLICATION NO: fill it if the child also wrote the KEA exam, so the two records are one child with at most one seat.",
 "• OPTION 1, OPTION 2, …: school codes of the child's own district, in order of preference.",
 "",
 "Upload: Administration → Special-category applications. Excel or CSV."])
wb.save(f"{OUT}/3-special-register-format.xlsx")
print("ok")

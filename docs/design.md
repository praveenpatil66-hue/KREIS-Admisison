# Design

## Purpose

From 2027-28, track every class 6 seat in all KREIS schools, seat by seat, from allotment to
admission or vacancy, so that every report (district abstract, A–E special-category report,
division view) comes from the same records and always adds up.

## People

| Role | Sees | Can change |
|---|---|---|
| School | its own seats and students | its students' outcome, while the round is open |
| District officer | its district | nothing |
| Division officer | its division (Belagavi, Bengaluru, Kalaburagi, Mysuru) | nothing |
| Head office | everything | seat matrix, rounds, logins, any student (also after a round closes), seat conversion |

Parents' mobile numbers are shown in full only to the school and head office; officers see the
last four digits. Every change, and every officer view of a school's student list, is logged.

## Data

- **School**: code, name, district, division, taluk, school category, scheme, type.
- **Seat**: one row per seat in the seat matrix for a year: student category (2A, 2B, 3A, 3B, C1,
  GM, SC with internal A/B/C, ST), gender, group (regular or special A–E), local/non-local.
  `OriginalGroup` keeps the special group after a seat is converted to regular.
- **Round**: number, name, opening and closing date set by head office, closed flag.
- **Allotment**: one student allotted to one seat in one round: allotment number, name, gender,
  special sub-category (A1–E1), status, SATS ID, admission date, certificates checked,
  parent's mobile, reason, date left.
- **Audit**: who did what and when, with before → after.

A seat is *held* while it has an allotment that is Allotted or Admitted; otherwise it is vacant.
There is no separate seat status to fall out of step.

## Seat life cycle

```
Vacant → Allotted (round n) → Admitted → Left → Vacant
                           ↘ Not reported / Declined → Vacant (offered again next round)
Special seat still vacant after the last special round → converted to regular
(same category, gender, local/non-local)
```

## Imports

- **Seat matrix** (.xlsx, the sheet "Export Worksheet (edit)" plus "ABSTRACT"): every seat code
  is parsed and checked against its columns; every school must be in ABSTRACT, and each school's
  seat count must equal its ABSTRACT total. Schools that already have allotments keep their seats.
- **Allotment export** (.xlsx or .csv) from the online allotment system. Columns (provisional,
  until a real export is available): `ALLOTMENT NO`, `STUDENT NAME`, `GENDER`, `SCHOOL CODE`,
  `ALLOTTED CATEGORY`, optional `SPECIAL SUB CATEGORY`, `SATS ID`. Checks: school exists, enough
  vacant seats with that code, gender matches the seat, sub-category belongs to the seat's group,
  allotment number not used before. Any problem: nothing is saved.
- **Vacant seats** export (CSV) to send back to the allotment system for the next round.

## Admission rules (confirmed by KREIS, 20-12-2026)

- SATS ID: 6–12 digits, unique among students currently admitted or allotted.
- Income certificate: always required. Caste certificate: required except for GM.
  Special-category certificate: required for a special (A–E) seat.
- Admission date: not in the future, not before the round opened.
- Open question, to decide later: whether the website should also hold the number of applications
  received (today it starts at allotment; applications are in the allotment system).

## Technology

ASP.NET Core 8 Razor Pages, Entity Framework Core 8, ASP.NET Core Identity, ClosedXML.
SQL Server on the KREIS IIS server; SQLite for development and tests. The tables are created on
first start. English and Kannada: `src/KreisAdmission.Web/Resources/kn.json` maps each English
screen text to Kannada; anything missing shows in English.

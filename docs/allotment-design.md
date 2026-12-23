# Class 6 seat allotment: design for approval

**Status:** approved by KREIS and built, 21-12-2026. The rules read from the GOs (district-wise ranks, the special-category register, filling empty seats under GO 12-11-2021 para 10, staff children) are in [allotment-rules.md](allotment-rules.md), which takes precedence where the two differ. The KEA file columns are provisional until
KEA's real file (with made-up names) is shared.

## What changes

Until now the website imported an allotment made somewhere else. From now on **the website makes
the allotment itself**, from the student list KEA sends:

1. **State rounds:** head office runs them, for all students and all schools.
2. **District rounds:** after the state rounds, each district officer runs them, for their own district.

**Firm rule:** a principal can admit only a student allotted through the website. There is no
admission by letter or by any other route. Every allotment shows in the school's principal login
as soon as it is confirmed. The external allotment file import is removed, so the website's own
allotment is the only way a student reaches a school.

## The student list from KEA

Head office imports KEA's file (Excel or CSV) once, and again whenever KEA sends corrections.
Each student needs:

| Item | Use |
|---|---|
| KEA application number | Identifies the student; never used twice |
| KEA rank | Merit order. KEA gives ranks district-wise: unique within a district, used as they are |
| Marks | Shown and kept for the record |
| Name, gender, date of birth | Allotment and admission |
| Category | 2A, 2B, 3A, 3B, C1, GM, SC-A, SC-B, SC-C or ST |
| Special category claimed (optional) | One or more A–E sub-categories, for example "C2, D1". Claimed only; the principal checks the certificate at admission |
| District and taluk of residence | Decides whether the student is local at a school |
| Parent's mobile | For the admission OTP |
| School options | The schools the student wants, in order of preference |

The import checks everything before saving anything, as the seat matrix import does:
- every school option exists
- the category and sub-category are valid
- the taluk belongs to the district
- no application number or rank is repeated

**Needed from KREIS:** a sample of KEA's real file with made-up names, to fix the exact columns.

## Who can take which seat

A student can take a seat at a school only if **all** of these match:

| Rule | Decided |
|---|---|
| **School** | It must be in the student's own list of options |
| **Category** | The seat's category equals the student's. GM seats go only to GM students. SC-A, SC-B and SC-C are separate |
| **Gender** | Girls' seats only for girls, boys' seats only for boys |
| **Local** | A student is local at a school in **their own taluk of residence**. There they can take a local or a non-local seat. At a school in another taluk they can take only a non-local seat |
| **Special** | A student who claims a special category competes **only** for seats of that special group (A–E). A student with no claim competes only for regular seats |

When more than one seat at a school fits a student, the website gives a local seat before a
non-local one. That leaves the non-local seats free for students from other taluks.

## How a state round works (head office)

1. **Choose who takes part:**
   - every student not yet allotted
   - admitted students whose parent asked for an upgrade (see below)
2. **Preview.** The website goes through the students in **KEA rank order**. Each student gets
   the **first school in their own list** that still has a seat they can take. A student who
   gets none stays unallotted, and the website records the reason (for example "no seat left in
   any of 5 options for SC-A girl, special C").
3. **Head office checks the preview.** It shows how many students are allotted and unallotted,
   school-wise and category-wise. It can be downloaded as Excel.
4. **Confirm.** Head office sets the last date for schools and confirms. Every allotment appears
   at once in the principal's login. Each one shows the student's rank, which option it was (for
   example "option 2 of 5") and the seat's tag.
5. **Nothing can be confirmed twice.** If the seats changed after the preview was made, for
   example because a school admitted someone, the website asks for a fresh preview.

## Upgrades

- When admitting a student, the principal asks the parent and can tick **"wants a higher option"**.
- The parent's OTP confirms the admission and this choice together.
- In the next round, that student takes part for **schools above their current one** in their own list.
  The order is the same as for everyone: regular seats in all options first, then special seats. So a
  child on a regular seat moves only to a **regular** seat at a higher option; a special seat at a higher
  option is not better than the regular seat they hold. A child on a special seat may move to a regular
  seat, even at a lower option, or to a special seat of their group at a higher option.
- If they get a higher school, they are moved and their old seat goes back into the same round.
  The website keeps re-checking until no student could get a better seat that someone with a
  lower rank took. So merit order is always respected.
- If they get nothing higher, they keep their seat. A student never loses a seat because of an upgrade.
- Both schools see the move: the old school sees "moved to a higher option", and the new school
  sees the student waiting to be admitted.

## District rounds (district officer)

After the last state round, head office **hands over to districts**. From then on, each district
officer has an **Allotment** page:

- **Students:** unallotted students **living in that district**, plus their upgrade requests.
- **Schools:** each student still gets a school **only from their own list**, and only schools in
  that district.
- **Order and rules:** the same merit order and seat rules as the state rounds.
- **Confirming:** the officer previews, checks and **confirms**. The students then appear in the
  principals' logins straight away. Head office sees every district round and can correct it.
- **Limits:** a district officer cannot see or allot another district's students or seats.

## After a round closes

- **Did not report or declined:** the seat goes back into the next round.
- **Special seats still empty:** they stay special (GO 27-04-2026). They go to other special
  groups in the district rounds, then to special children of other districts in head office's
  division round. See [allotment-rules.md](allotment-rules.md).
- **Every allotment is recorded:** the round, the student's rank and option, who confirmed it,
  and when.

## Screens

| Who | New screens |
|---|---|
| Head office | KEA students (import, search, unallotted list and reasons), Allotment rounds (choose students, preview, confirm, download), Hand over to districts |
| District officer | Allotment (preview and confirm for the district, download), plus the current dashboard |
| Principal | No change, except the new "wants a higher option" tick and the student's rank and option on the student page and slip |

Everything is in English and Kannada and works on phones, like the rest of the website.

## Checks the website will be tested against

- A better-ranked student is never left without a seat that a lower-ranked student got, for any
  school both of them listed.
- No school ever gets more students than its seats, and no seat is given twice.
- The category, gender, local and special rules above, each with its own test.
- An upgrade moves a student only to a higher option and frees the old seat for others in the same round.
- A district round touches only that district's students and seats.
- Head office and district officers can confirm only a preview made on the current seats.
- A real-size run: about 41,000 students and 43,000 seats in under a minute.

## How it is built

- `KeaImport` reads and checks KEA's file; `MeritEngine` makes the allotment in memory;
  `AllotmentRunner` loads the seats and students, previews, and confirms.
- The engine is student-proposing deferred acceptance with KEA rank as every seat's priority, and
  an upgrading student first on their own seat. With one merit order this gives exactly the
  "rank order, first school in your own list" result, and seats freed by upgrades are offered
  again within the same round. A test compares it with a plain rank-order allotment on random data.
- A preview carries a fingerprint of every seat, allotment and KEA student it used. Confirming
  runs the round again and is refused if the fingerprint changed.
- Real size (47,000 made-up students, the 2026-27 seat matrix of 43,070 seats): preview in about
  2 seconds, confirm in about 11 seconds.

## Open questions: what was built (KREIS can change these)

1. **Did not report:** if a student did not report in round 1, can they be allotted again in a
   later round, or are they out? Built as proposed: out of state rounds; the district officer
   can bring them back in a district round with a tick box.
2. **After conversion:** replaced by GO 27-04-2026: special seats are no longer converted to
   regular seats, and children who claimed a special category compete only for special seats.
3. **Number of options:** how many schools can a student list? This only matters for the file layout.
4. **Results to students:** does KEA or KREIS tell students their result? Built: head office can
   download every student's result (rank, school, option, or the reason for no seat) from the
   KEA students page, for KEA or for SMS.

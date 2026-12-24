# Class 6 admission rules as built (from the Government Orders)

This page sets out, in our own words, how the website applies the Government Orders (GOs) on class 6
admission to KREIS residential schools. It also records what KREIS decided where a GO leaves room,
and the questions still open. The GOs themselves are the authority. If this page and a GO disagree,
the GO is right and the website should be changed. Where two GOs differ, the **latest GO** is
followed (KREIS decision); GO 27-04-2026 is the latest on special seats.

## Seats

- Each school's seats come from the year's seat matrix. Every seat has a tag: social category
  (SC-A, SC-B, SC-C, ST, Category-1, 2A, 2B, 3A, 3B, and GM where the matrix has it), gender,
  group (regular, or special group A to E) and local or non-local.
- **Regular seats** (about half) are filled from the KEA entrance exam list by merit and reservation.
- **Special seats** (groups A 5%, B 10%, C 15%, D 10%, E 10%) are filled without the exam, by
  district committees, from special-category applications.
- **Local** means the school's own taluk; **non-local** means the other taluks of the same district.
  A local seat goes to a child living in the school's taluk. Non-local seats are open to any child
  of the district.
- **District as unit:** a child's school options must all be in the child's own district.

## Regular seats: the KEA list

- KEA sends **marks, not ranks** (KREIS, 21-12-2026). The website ranks each district's children by marks,
  highest first. A child's options must all be in their own district, so children compete only within it.
- **Equal marks (KREIS, 24-12-2026):** the older child first (date of birth), then the lower
  application number. The preview marks every child whose marks equal another child's in the district.
- If KEA does send a rank for every child, that rank is used as given (a file with ranks for only some
  children is refused).
- A round goes through the students in merit order. Each student gets the first school in their own list
  that has a regular seat matching their category, gender and locality (a local seat first, if they live in
  the school's taluk). A better-ranked student is never left without a seat a lower-ranked student of the
  same district got.
- **GM (general merit) seats are open to every child by marks** (KREIS, 22-12-2026). At each school a child
  tries the GM seat before a seat of their own category, so the reserved seat stays for the next child of that
  category. Gender and local/non-local still apply. The same holds for a special seat tagged GM: any special
  child of that group can take it. An empty GM seat is not re-tagged under para 10 while any child of its
  gender is waiting for that school.

## Special seats: the register

- Head office imports the **special-category register** (Administration → Special-category
  applications): application number, date and time received, the groups claimed, the child's
  district, taluk, gender, category, school options, whether the documents were verified, and the
  KEA application number if the child also wrote the exam.
- A child may claim **more than one** special group (for example "C1, D1") and competes for each.
  The same goes for the special category column of the KEA list.
- Only applications with **documents verified** take part.
- **Order inside each district:** children who wrote the KEA exam come first, in KEA rank order;
  then the others in the order their applications were received.
- **Special seats are for special-category children only** (GO 27-04-2026): a child with no claim never
  takes a special seat, and special seats are never turned into regular seats.
- **Regular first, then special** (KREIS, 21-12-2026): the special list comes from KEA with marks. A child
  who claims a special group and has KEA marks first tries **regular** seats in all their options by merit;
  only if none is free do they take a seat of their special group (in the special order below). A child on
  the committees' register without KEA marks takes only special seats.
- When a register entry has a KEA application number, the two are the same child: one record in
  the rounds, holding at most one seat. Their claims are the union of both lists.

## Rounds

- Head office runs **state rounds** first. When the state rounds are over it **hands over** to the
  districts, and each district officer runs **district rounds** for their own district's remaining
  children and seats.
- Every round is a preview first; nothing changes until the officer confirms. Confirmed students
  appear at once in the principal's login, and the school admits them through the website. No
  admission is made by letter or outside the website.

## Special seats left empty (GO 27-04-2026)

The GO widens an empty special seat step by step, always to special-category children and always
keeping the seat's social category and gender:

1. **State rounds:** each special seat goes only to children of its own group (A to E).
2. **District rounds:** a special seat that no child of its own group in the district takes goes to
   a special child of **another group** of the same district. A child of the seat's own group always
   comes before a child of another group, and every child first tries the seats of their own groups
   in all their schools before another group's seat.
3. **Division round** (Administration → Division round for special children, head office only,
   after the district rounds): special children of the division who still hold no seat are placed on
   vacant special seats in **other districts of the same revenue division**. They are taken in the
   special order (exam-takers by rank, then by time received). Each child tries their own schools
   first, then the schools of the nearest other district, and so on. Local seats are open to them
   here. The school shows "placed by head office, outside the child's own list" instead of an option
   number. The child appears in that school's login like any other allotted student.

"Nearest" uses a list of neighbouring districts in each division (in the code, `Divisions.Neighbours`),
drawn from the map and confirmed by KREIS (24-12-2026):

| Division | District: nearest districts first |
|---|---|
| Belagavi | Bagalkote: Vijayapura, Belagavi, Gadag · Belagavi: Bagalkote, Vijayapura, Dharwad, Uttara Kannada · Dharwad: Gadag, Haveri, Belagavi, Uttara Kannada · Gadag: Dharwad, Haveri, Bagalkote · Haveri: Dharwad, Gadag, Uttara Kannada · Uttara Kannada: Belagavi, Dharwad, Haveri · Vijayapura: Bagalkote, Belagavi |
| Bengaluru | Bengaluru Urban: Bengaluru Rural, Ramanagara · Bengaluru Rural: Bengaluru Urban, Ramanagara, Tumakuru, Chikkaballapura, Kolar · Chikkaballapura: Kolar, Bengaluru Rural, Tumakuru · Chitradurga: Davanagere, Tumakuru · Davanagere: Chitradurga, Shivamogga · Kolar: Chikkaballapura, Bengaluru Rural · Ramanagara: Bengaluru Urban, Bengaluru Rural, Tumakuru · Shivamogga: Davanagere · Tumakuru: Bengaluru Rural, Ramanagara, Chikkaballapura, Chitradurga |
| Kalaburagi | Ballari: Vijayanagara, Koppal, Raichur · Bidar: Kalaburagi · Kalaburagi: Bidar, Yadgiri · Koppal: Raichur, Ballari, Vijayanagara · Raichur: Yadgiri, Koppal, Ballari · Vijayanagara: Ballari, Koppal · Yadgiri: Kalaburagi, Raichur |
| Mysuru | Chamarajanagara: Mysuru · Chikkamagaluru: Hassan, Udupi, Dakshina Kannada · Dakshina Kannada: Udupi, Kodagu, Hassan, Chikkamagaluru · Hassan: Chikkamagaluru, Kodagu, Mandya, Mysuru, Dakshina Kannada · Kodagu: Mysuru, Hassan, Dakshina Kannada · Mandya: Mysuru, Hassan, Chamarajanagara · Mysuru: Mandya, Chamarajanagara, Kodagu, Hassan · Udupi: Dakshina Kannada, Chikkamagaluru |

Districts of the division not in a district's list come after it, in alphabetical order.

Earlier years' "convert unfilled special seats to regular" page has been removed. Seats converted
that way before stay in the converted-seats report.

## Empty seats after a round (GO 12-11-2021, para 10)

Page: **Fill empty seats as the GO says** (head office, or the district officer after hand-over).

- A **regular** seat that stays empty after a round, with no waiting child of its own kind (same
  school, category, gender and locality), is re-tagged:
  1. first to the **other gender of the same category** (co-education schools only; a girls' school
     stays girls', a boys' school stays boys');
  2. then to the next category, in this order (same gender before the other gender):

     | Empty seat | Passes to, in order |
     |---|---|
     | SC | ST, Category-1, 2A, 2B, 3A, 3B |
     | ST | SC, Category-1, 2A, 2B, 3A, 3B |
     | Category-1 | 2A, 2B, 3A, 3B, SC, ST |
     | 2A | Category-1, 2B, 3A, 3B, SC, ST |
     | 2B | Category-1, 2A, 3A, 3B, SC, ST |
     | 3A | Category-1, 2A, 2B, 3B, SC, ST |
     | 3B | Category-1, 2A, 2B, 3A, SC, ST |

- A seat is re-tagged only if a child of the new kind is actually waiting for that school, so seats
  are not moved for nobody.
- "Waiting" counts every KEA child still without a seat, special claimants included, since they try
  regular seats first (KREIS, 21-12-2026). Register children without KEA marks are not counted.
- Head office can change the order (Administration → Order of categories for empty seats); every
  change is in the change history.
- Each re-tagged seat keeps its original seat-matrix tag, the date and who changed it. Schools see
  this on their seat register, and head office sees it in the converted-seats report.
- Special seats are **not** changed here; they follow GO 27-04-2026 (above).

## Staff children

- A child of the school's staff can be admitted above the school's seats **only as an exception
  approved by head office** (Administration → Staff children). Head office writes the reason
  (staff member, post, order number).
- The child gets an **extra seat**, marked "Extra (staff child)". It is outside the seat matrix
  totals, outside every merit round and every report of seats filled. The school admits the child
  through the website like any other student.

## Orders read as data, not rules

- The Sevalal school (75% Banjara/Lambani SC, 25% other SC) and the D. Devaraj Urs schools for
  nomadic communities (60 seats a class) are set through the seat matrix: their seats carry those
  tags, so the rounds fill them like any other seat.
- The 29-08-2023 order giving nomadic (Alemari) children a statewide share of vacant seats is
  treated as an order for that year, replaced by GO 27-04-2026.

## Children who are not placed by head office directly

Head office does not place farmer-suicide or COVID-orphan children directly on the website (KREIS
decision).

## Decided by KREIS (21-12-2026)

- **2B line of GO 12-11-2021 para 10:** the printed order has a typing mistake. An empty 2B seat
  passes to Category-1, 2A, 3A, 3B, SC, ST.
- **No state round after the district rounds:** state rounds, then hand-over, then district rounds,
  then head office's division round for special children.
- **SC internal groups:** an empty SC-A seat passes to SC-B and SC-C first, then ST.
- **GM seats (22-12-2026):** open to every child by marks, not only GM-category children.
- **Equal marks (24-12-2026):** the older child first, then the lower application number.
- **Nearest districts (24-12-2026):** the map-based order in the table above is confirmed for every
  district of all four divisions (for Belagavi: Bagalkote, Vijayapura, Dharwad, Uttara Kannada, then
  Gadag and Haveri).
- **Seat matrix as given (24-12-2026):** the website allots seats exactly as the KREIS seat matrix lists
  them. A school's seats are not reshaped to match its type, for example an SC school whose seats
  follow another type's pattern.

## Open questions (current behaviour until KREIS decides)

1. **Local seats with no local child:** can an empty local (75%) seat go to a child from another
   taluk of the same district, and from which round? Now: local seats stay for children of the
   school's taluk.

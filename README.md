# KREIS class 6 admissions

A website to track class 6 admissions in all KREIS residential schools in Karnataka, seat by seat,
from KEA's merit list through the website's own seat allotment to admission, for schools, district and division officers and
head office. English and Kannada.

- [Design](docs/design.md) · [Seat allotment](docs/allotment-design.md) · [Admission rules from the GOs](docs/allotment-rules.md)
- [Principal's guide](docs/principal-guide.md) · [ಕನ್ನಡ](docs/principal-guide-kn.md)
- [Guide for district and division officers](docs/officer-guide.md) · [ಕನ್ನಡ](docs/officer-guide-kn.md)
- [Installing on IIS](deploy/INSTALL-IIS.md)

## Run it on your computer

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
dotnet test
cd src/KreisAdmission.Web
Bootstrap__AdminPassword='ChooseOne2027' dotnet run
```

Open the address it prints, sign in as `admin` with that password, and choose a new one. Then, under
Administration: upload the seat matrix, create school logins, import KEA's student list, then run
a state allotment round (preview, then confirm).
The local database is the file `kreis-admission.db`.

To check the real seat matrix against the import rules:

```bash
KREIS_SEAT_MATRIX=/path/to/seat-matrix.xlsx dotnet test --filter RealSeatMatrix
```

## Layout

| Folder | What |
|---|---|
| `src/KreisAdmission.Core` | seat codes, data model, seat matrix and KEA imports, merit allotment engine (`Allotting`), admission rules, reports |
| `src/KreisAdmission.Web` | the website (Razor Pages) |
| `tests/KreisAdmission.Tests` | tests |
| `deploy` | IIS install guide and publish script |
| `docs` | design and principal's guide |

## Data

No KREIS data is kept in this repository. The seat matrix, allotment lists, student details and
login lists are loaded into the running website by head office. Do not commit them
(`.gitignore` blocks .xlsx, .xls and .csv files).

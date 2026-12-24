# Installing the class 6 admissions website on IIS

For KREIS IT. The website is an ASP.NET Core 8 application that stores its data in SQL Server.

## 1. What the server needs

- Windows Server 2016 or later with IIS (Web Server role).
- The **ASP.NET Core 8.0 Hosting Bundle** (from Microsoft's .NET download page; pick
  "Hosting Bundle" under ASP.NET Core Runtime 8.0). Restart IIS after installing it: `iisreset`.
- **SQL Server** (Express is enough: about 45,000 seats and students a year).
- An **HTTPS certificate** for the website's address. The site refuses plain HTTP in production.
- **Disk space for photos and scanned documents** (see section 7): about 60 GB a year typical,
  up to about 400 GB a year if every file is at the size limit.
- The server must be allowed to reach **KREIS's SMS provider** (for the OTP sent to parents).

## 2. Build the package

On a computer with the .NET 8 SDK, from the repository folder:

```powershell
./deploy/publish.ps1          # writes the site to .\publish
```

On a Mac (with the .NET 8 SDK for macOS), from the repository folder in Terminal:

```bash
./deploy/publish-mac.sh       # runs the tests, writes the site to ./publish and packs it as kreis-site.zip
```

Both give the same package. Copy the `publish` folder (or unzip `kreis-site.zip`) on the server,
for example to `D:\Sites\KreisAdmission`.

## 3. Create the database

In SQL Server Management Studio create an empty database, for example `KreisAdmission`, and a
login the website will use, with `db_owner` on that database. The website creates the tables on
its first start and updates them itself when a new version needs new columns (EF Core
migrations), so keep `db_owner`, or run the update script yourself before each update:
`deploy/database-script.sql` (it is safe to run more than once).

## 4. Create the IIS site

1. IIS Manager → Application Pools → **Add**: name `KreisAdmission`,
   .NET CLR version **No Managed Code**.
2. Sites → **Add Website**: physical path `D:\Sites\KreisAdmission`, app pool `KreisAdmission`,
   binding **https** with the certificate. Add an http binding only if you redirect it to https.
3. Give the app pool account (`IIS AppPool\KreisAdmission`) **Modify** rights on
   `D:\Sites\KreisAdmission\App_Data` (create the folder). The site keeps its sign-in keys there,
   and students' photos and scanned documents in `App_Data\uploads` (or the `Uploads__Folder` you set).
4. Set the application pool's **Idle Time-out** to 0 so the site does not stop overnight
   (optional, makes the first page of the day faster).

## 5. Settings

Set these as environment variables for the site (IIS Manager → the site → Configuration Editor →
`system.webServer/aspNetCore` → environmentVariables), or in `appsettings.Production.json`
next to the DLLs. **Never put the production file in the git repository.**

| Setting | Value |
|---|---|
| `Database__Provider` | `SqlServer` |
| `ConnectionStrings__Admission` | `Server=.\SQLEXPRESS;Database=KreisAdmission;User Id=…;Password=…;TrustServerCertificate=True` |
| `Bootstrap__AdminPassword` | A temporary password for the first head office login (10+ characters, upper, lower, digit). **Remove it after the first sign-in.** |
| `Admission__DefaultYear` | `2027-28` (head office can change the year later on the Administration page) |
| `DataProtection__KeysFolder` | Optional. Default is `App_Data\keys` inside the site folder. |
| `Uploads__Folder` | Optional. Where photos and documents are kept. Default `App_Data\uploads`. Use a data disk, e.g. `E:\KreisUploads`, and give the app pool account Modify rights on it. |
| `Sms__Url` | The SMS provider's send address. Until it is set, OTPs are only written to the log (testing). |
| `Sms__Method`, `Sms__ContentType`, `Sms__Body` | `GET` or `POST`, and for POST the body template, e.g. `{"to":"{mobile91}","sender":"{sender}","template":"{template}","text":"{message}"}`. |
| `Sms__ApiKey`, `Sms__ApiKeyHeader` | The provider's key, and the header it goes in (or use `{apikey}` in the URL/body). **Settings only; never in the repository.** |
| `Sms__SenderId`, `Sms__TemplateId` | DLT sender ID and the DLT template ID of the OTP message. |
| `Sms__SuccessContains` | Optional text the provider's reply contains when the SMS was accepted. |
| `Sms__OtpMessage` | Must match the DLT-approved template exactly. Default: `{otp} is the OTP to confirm class 6 admission of {student} at KREIS school {school}. Valid for 10 minutes. -KREIS` |
| `Sms__ParentMessages` | `true` (default): parents get an SMS when a seat is allotted, when the admission is confirmed and when a school records "did not join". `false` turns these off (the OTP still works). |
| `Sms__AllottedTemplateId`, `Sms__AdmittedTemplateId`, `Sms__NotJoinedTemplateId` | DLT template IDs of the three parent messages. A message type whose ID is not set is held in the queue, not sent. |
| `Sms__AllottedMessage`, `Sms__AdmittedMessage`, `Sms__NotJoinedMessage` | The wording; must match the DLT templates exactly (Kannada wording is allowed if approved that way). Defaults are on the head office page **Administration → SMS to parents**. |
| `Sms__Helpline` | KREIS helpline number put in the "did not join" message. |
| `Sms__BatchSize`, `Sms__Worker` | Messages sent every 30 seconds (default 200), and `false` to switch the sender off on a second server. |

Placeholders in `Sms__Url` and `Sms__Body`: `{mobile}` (10 digits), `{mobile91}` (91 + 10 digits),
`{message}`, `{sender}`, `{template}`, `{apikey}`. Register the OTP template with DLT as:
`{#var#} is the OTP to confirm class 6 admission of {#var#} at KREIS school {#var#}. Valid for 10 minutes. -KREIS`

`appsettings.Production.json` example:

```json
{
  "Database": { "Provider": "SqlServer" },
  "ConnectionStrings": { "Admission": "Server=.\\SQLEXPRESS;Database=KreisAdmission;User Id=kreisweb;Password=CHANGE-ME;TrustServerCertificate=True" },
  "Bootstrap": { "AdminPassword": "CHANGE-ME-ONCE" }
}
```

## 6. First start

1. Browse to the site. The tables are created on the first start.
2. Sign in as `admin` with the bootstrap password; the site makes you choose a new one.
3. Remove `Bootstrap__AdminPassword` from the settings and recycle the app pool.
4. Head office then sets up the year, in this order (the Administration page numbers the steps):
   1. **Seat matrix:** upload the year's seat matrix Excel file.
   2. **Logins:** create the school logins (the temporary passwords download once), then the
      district and division officer logins.
   3. **KEA students:** import KEA's merit list (district-wise ranks, categories, special
      categories claimed, school options).
   4. **Special-category applications:** import the register of verified A–E applications.
   5. **Allotment rounds:** run the state rounds (preview, then confirm), then **hand over** to the
      districts. District officers run their district rounds; head office then runs the
      **division round** for special children still without a seat (GO 27-04-2026).
   The rules the rounds follow are in `docs/allotment-rules.md`.

If the site does not start, set `stdoutLogEnabled="true"` in `web.config`, create a `logs`
folder, recycle the app pool and read the log.

If pages do not move from http to https, add the setting `ASPNETCORE_HTTPS_PORT` = `443`.
IIS accepts uploads up to 30 MB by default, which is enough (photos ≤ 500 KB, documents ≤ 2 MB,
the KEA list and seat matrix a few MB). Raise `maxAllowedContentLength` only if an import is refused.

## 7. Backups and updates

- Back up the SQL Server database every night and before importing a round. Keep the
  `App_Data\keys` folder too (without it everyone is signed out once, nothing else is lost).
- Back up the **uploads folder** every night with the database: the database only records which
  file belongs to which student; the files themselves are in the folder.
- Storage: about 41,000 students a year, each with a photo (≤ 500 KB) and up to 5 scans (≤ 2 MB each).
  Typical scans are about 300 KB, so plan for ~60 GB a year, and up to ~400 GB a year at the limits.
- To update: stop the app pool, copy the new `publish` folder over the old one (keep
  `App_Data` and `appsettings.Production.json`), start the app pool.
- From a Mac: run `./deploy/publish-mac.sh`, copy `kreis-site.zip` to the server (for example
  through a folder shared in the Remote Desktop app), back up, stop the app pool, unzip it over
  the site folder and replace the files, then start the app pool. The zip holds neither
  `App_Data` nor `appsettings.Production.json`, so those stay as they are.

## 8. Before the first admission season

- **SMS:** the provider's details in the settings, the OTP template and the three parent-message templates approved on DLT, the helpline number, and one test
  OTP sent to a KREIS mobile. Until then head office issues one-time codes (Administration → OTP
  requests), so admissions are not blocked.
- **KEA file:** check one real KEA list against the column names the import expects (Administration
  → KEA students shows them). The layout is provisional until KEA confirms it.
- **Trial run:** import the real seat matrix and a copy of the KEA list into a test database, run a
  state round preview and check a few schools by hand before the real rounds.
- **Rules still open** (the website keeps its current behaviour until KREIS decides): local seats
  for other-taluk children, SC-A seats passing to SC-B/SC-C, and the nearest-district list used by
  the division round. See `docs/allotment-rules.md`.
- **Repository:** keep the code repository private.

## 9. Security checklist

- HTTPS only; the site sends HSTS and a strict Content-Security-Policy.
- The school-logins CSV that head office downloads holds passwords: deliver each principal's
  password privately and delete the file afterwards.
- Student data (names, SATS IDs, parents' mobiles, addresses, photos, certificates) is personal
  data: restrict server access, the uploads folder and backups to KREIS IT staff. The uploads
  folder must not be inside the website's `wwwroot`; files are opened only through the site,
  by the school itself and head office, and every document opened is logged.
- OTPs are stored only as hashes. The SMS API key goes in the server settings only.

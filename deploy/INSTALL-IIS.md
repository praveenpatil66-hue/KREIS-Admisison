# Installing the class 6 admissions website on IIS

For KREIS IT. The website is an ASP.NET Core 8 application that stores its data in SQL Server.

## 1. What the server needs

- Windows Server 2016 or later with IIS (Web Server role).
- The **ASP.NET Core 8.0 Hosting Bundle** (from Microsoft's .NET download page; pick
  "Hosting Bundle" under ASP.NET Core Runtime 8.0). Restart IIS after installing it: `iisreset`.
- **SQL Server** (Express is enough: about 45,000 seats and students a year).
- An **HTTPS certificate** for the website's address. The site refuses plain HTTP in production.

## 2. Build the package

On a computer with the .NET 8 SDK, from the repository folder:

```powershell
./deploy/publish.ps1          # writes the site to .\publish
```

Copy the `publish` folder to the server, for example to `D:\Sites\KreisAdmission`.

## 3. Create the database

In SQL Server Management Studio create an empty database, for example `KreisAdmission`, and a
login the website will use, with `db_owner` on that database (needed the first time, to create
the tables; you can lower it to `db_datareader` + `db_datawriter` afterwards).

## 4. Create the IIS site

1. IIS Manager → Application Pools → **Add**: name `KreisAdmission`,
   .NET CLR version **No Managed Code**.
2. Sites → **Add Website**: physical path `D:\Sites\KreisAdmission`, app pool `KreisAdmission`,
   binding **https** with the certificate. Add an http binding only if you redirect it to https.
3. Give the app pool account (`IIS AppPool\KreisAdmission`) **Modify** rights on
   `D:\Sites\KreisAdmission\App_Data` (create the folder). The site keeps its sign-in keys there.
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
4. Head office then: uploads the seat matrix (Administration → Seat matrix), creates the school
   logins (Administration → Logins, which downloads the temporary passwords once), creates the
   division and district officer logins, and imports round 1.

If the site does not start, set `stdoutLogEnabled="true"` in `web.config`, create a `logs`
folder, recycle the app pool and read the log.

## 7. Backups and updates

- Back up the SQL Server database every night and before importing a round. Keep the
  `App_Data\keys` folder too (without it everyone is signed out once, nothing else is lost).
- To update: stop the app pool, copy the new `publish` folder over the old one (keep
  `App_Data` and `appsettings.Production.json`), start the app pool.

## 8. Security checklist

- HTTPS only; the site sends HSTS and a strict Content-Security-Policy.
- The school-logins CSV that head office downloads holds passwords: deliver each principal's
  password privately and delete the file afterwards.
- Student data (names, SATS IDs, parents' mobiles) is personal data: restrict server access and
  database backups to KREIS IT staff.

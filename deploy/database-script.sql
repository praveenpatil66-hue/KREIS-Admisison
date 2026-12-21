IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [AspNetRoles] (
        [Id] nvarchar(450) NOT NULL,
        [Name] nvarchar(256) NULL,
        [NormalizedName] nvarchar(256) NULL,
        [ConcurrencyStamp] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetRoles] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [AspNetUsers] (
        [Id] nvarchar(450) NOT NULL,
        [DisplayName] nvarchar(150) NOT NULL,
        [Role] nvarchar(20) NOT NULL,
        [SchoolCode] int NULL,
        [District] nvarchar(60) NULL,
        [Division] nvarchar(30) NULL,
        [MustChangePassword] bit NOT NULL,
        [Disabled] bit NOT NULL,
        [UserName] nvarchar(256) NULL,
        [NormalizedUserName] nvarchar(256) NULL,
        [Email] nvarchar(256) NULL,
        [NormalizedEmail] nvarchar(256) NULL,
        [EmailConfirmed] bit NOT NULL,
        [PasswordHash] nvarchar(max) NULL,
        [SecurityStamp] nvarchar(max) NULL,
        [ConcurrencyStamp] nvarchar(max) NULL,
        [PhoneNumber] nvarchar(max) NULL,
        [PhoneNumberConfirmed] bit NOT NULL,
        [TwoFactorEnabled] bit NOT NULL,
        [LockoutEnd] datetimeoffset NULL,
        [LockoutEnabled] bit NOT NULL,
        [AccessFailedCount] int NOT NULL,
        CONSTRAINT [PK_AspNetUsers] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [Audit] (
        [Id] bigint NOT NULL IDENTITY,
        [At] datetime2 NOT NULL,
        [User] nvarchar(100) NOT NULL,
        [Action] nvarchar(60) NOT NULL,
        [Entity] nvarchar(40) NOT NULL,
        [EntityId] nvarchar(40) NULL,
        [SchoolCode] int NULL,
        [Details] nvarchar(max) NULL,
        CONSTRAINT [PK_Audit] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [Rounds] (
        [Id] int NOT NULL IDENTITY,
        [Year] nvarchar(9) NOT NULL,
        [Number] int NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [OpensOn] date NOT NULL,
        [ClosesOn] date NOT NULL,
        [ClosedByHeadOffice] bit NOT NULL,
        [ImportedAt] datetime2 NOT NULL,
        [ImportedBy] nvarchar(100) NOT NULL,
        [SourceFile] nvarchar(260) NULL,
        CONSTRAINT [PK_Rounds] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [Schools] (
        [Code] int NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [District] nvarchar(60) NOT NULL,
        [Division] nvarchar(30) NOT NULL,
        [Taluk] nvarchar(60) NOT NULL,
        [SchoolCategory] nvarchar(4) NOT NULL,
        [Scheme] nvarchar(20) NOT NULL,
        [Type] nvarchar(10) NOT NULL,
        [Phone] nvarchar(20) NULL,
        CONSTRAINT [PK_Schools] PRIMARY KEY ([Code])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [Settings] (
        [Key] nvarchar(60) NOT NULL,
        [Value] nvarchar(200) NOT NULL,
        CONSTRAINT [PK_Settings] PRIMARY KEY ([Key])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [AspNetRoleClaims] (
        [Id] int NOT NULL IDENTITY,
        [RoleId] nvarchar(450) NOT NULL,
        [ClaimType] nvarchar(max) NULL,
        [ClaimValue] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetRoleClaims] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AspNetRoleClaims_AspNetRoles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [AspNetRoles] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [AspNetUserClaims] (
        [Id] int NOT NULL IDENTITY,
        [UserId] nvarchar(450) NOT NULL,
        [ClaimType] nvarchar(max) NULL,
        [ClaimValue] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetUserClaims] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AspNetUserClaims_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [AspNetUserLogins] (
        [LoginProvider] nvarchar(450) NOT NULL,
        [ProviderKey] nvarchar(450) NOT NULL,
        [ProviderDisplayName] nvarchar(max) NULL,
        [UserId] nvarchar(450) NOT NULL,
        CONSTRAINT [PK_AspNetUserLogins] PRIMARY KEY ([LoginProvider], [ProviderKey]),
        CONSTRAINT [FK_AspNetUserLogins_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [AspNetUserRoles] (
        [UserId] nvarchar(450) NOT NULL,
        [RoleId] nvarchar(450) NOT NULL,
        CONSTRAINT [PK_AspNetUserRoles] PRIMARY KEY ([UserId], [RoleId]),
        CONSTRAINT [FK_AspNetUserRoles_AspNetRoles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [AspNetRoles] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_AspNetUserRoles_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [AspNetUserTokens] (
        [UserId] nvarchar(450) NOT NULL,
        [LoginProvider] nvarchar(450) NOT NULL,
        [Name] nvarchar(450) NOT NULL,
        [Value] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetUserTokens] PRIMARY KEY ([UserId], [LoginProvider], [Name]),
        CONSTRAINT [FK_AspNetUserTokens_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [Seats] (
        [Id] int NOT NULL IDENTITY,
        [Year] nvarchar(9) NOT NULL,
        [SchoolCode] int NOT NULL,
        [MatrixNo] int NOT NULL,
        [Category] nvarchar(2) NOT NULL,
        [ScInternal] nvarchar(1) NULL,
        [Gender] nvarchar(1) NOT NULL,
        [Group] nvarchar(3) NOT NULL,
        [OriginalGroup] nvarchar(3) NOT NULL,
        [Locality] nvarchar(1) NOT NULL,
        [ConvertedAt] datetime2 NULL,
        [ConvertedBy] nvarchar(100) NULL,
        [ConvertedAfterRound] int NULL,
        CONSTRAINT [PK_Seats] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Seats_Schools_SchoolCode] FOREIGN KEY ([SchoolCode]) REFERENCES [Schools] ([Code]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [Allotments] (
        [Id] int NOT NULL IDENTITY,
        [RoundId] int NOT NULL,
        [SeatId] int NOT NULL,
        [Year] nvarchar(9) NOT NULL,
        [AllotmentNo] nvarchar(40) NOT NULL,
        [StudentName] nvarchar(150) NOT NULL,
        [Gender] nvarchar(1) NOT NULL,
        [SubGroup] nvarchar(3) NULL,
        [Status] int NOT NULL,
        [SatsId] nvarchar(20) NULL,
        [AdmittedOn] date NULL,
        [CasteCertificateChecked] bit NOT NULL,
        [IncomeCertificateChecked] bit NOT NULL,
        [SpecialCertificateChecked] bit NOT NULL,
        [ParentMobile] nvarchar(15) NULL,
        [Reason] nvarchar(300) NULL,
        [LeftOn] date NULL,
        [DateOfBirth] date NULL,
        [FatherName] nvarchar(150) NULL,
        [MotherName] nvarchar(150) NULL,
        [GuardianName] nvarchar(150) NULL,
        [GuardianMobile] nvarchar(15) NULL,
        [AddressLine] nvarchar(200) NULL,
        [Village] nvarchar(100) NULL,
        [Taluk] nvarchar(60) NULL,
        [AddressDistrict] nvarchar(60) NULL,
        [Pin] nvarchar(6) NULL,
        [CasteCertificateNo] nvarchar(40) NULL,
        [IncomeCertificateNo] nvarchar(40) NULL,
        [AnnualIncome] bigint NULL,
        [DeclarationConfirmed] bit NOT NULL,
        [ConfirmedBy] nvarchar(20) NULL,
        [HostelJoinedOn] date NULL,
        [TcReceived] bit NOT NULL,
        [TcNumber] nvarchar(40) NULL,
        [UpdatedAt] datetime2 NOT NULL,
        [UpdatedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_Allotments] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Allotments_Rounds_RoundId] FOREIGN KEY ([RoundId]) REFERENCES [Rounds] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Allotments_Seats_SeatId] FOREIGN KEY ([SeatId]) REFERENCES [Seats] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [AdmissionOtps] (
        [Id] int NOT NULL IDENTITY,
        [AllotmentId] int NOT NULL,
        [Source] int NOT NULL,
        [CodeHash] nvarchar(64) NOT NULL,
        [Salt] nvarchar(40) NOT NULL,
        [SentTo] nvarchar(15) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [ExpiresAt] datetime2 NOT NULL,
        [WrongTries] int NOT NULL,
        [UsedAt] datetime2 NULL,
        [CreatedBy] nvarchar(100) NOT NULL,
        [Reason] nvarchar(300) NULL,
        CONSTRAINT [PK_AdmissionOtps] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AdmissionOtps_Allotments_AllotmentId] FOREIGN KEY ([AllotmentId]) REFERENCES [Allotments] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [OtpRequests] (
        [Id] int NOT NULL IDENTITY,
        [AllotmentId] int NOT NULL,
        [SchoolCode] int NOT NULL,
        [RequestedAt] datetime2 NOT NULL,
        [RequestedBy] nvarchar(100) NOT NULL,
        [Note] nvarchar(300) NULL,
        [Status] int NOT NULL,
        [IssuedAt] datetime2 NULL,
        [IssuedBy] nvarchar(100) NULL,
        CONSTRAINT [PK_OtpRequests] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_OtpRequests_Allotments_AllotmentId] FOREIGN KEY ([AllotmentId]) REFERENCES [Allotments] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE TABLE [StudentFiles] (
        [Id] int NOT NULL IDENTITY,
        [AllotmentId] int NOT NULL,
        [Kind] int NOT NULL,
        [FileName] nvarchar(200) NOT NULL,
        [ContentType] nvarchar(50) NOT NULL,
        [Size] bigint NOT NULL,
        [StoredName] nvarchar(200) NOT NULL,
        [UploadedAt] datetime2 NOT NULL,
        [UploadedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_StudentFiles] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_StudentFiles_Allotments_AllotmentId] FOREIGN KEY ([AllotmentId]) REFERENCES [Allotments] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_AdmissionOtps_AllotmentId] ON [AdmissionOtps] ([AllotmentId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_Allotments_RoundId] ON [Allotments] ([RoundId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_Allotments_SatsId] ON [Allotments] ([SatsId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_Allotments_SeatId] ON [Allotments] ([SeatId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_Allotments_Status] ON [Allotments] ([Status]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Allotments_Year_AllotmentNo] ON [Allotments] ([Year], [AllotmentNo]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_AspNetRoleClaims_RoleId] ON [AspNetRoleClaims] ([RoleId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [RoleNameIndex] ON [AspNetRoles] ([NormalizedName]) WHERE [NormalizedName] IS NOT NULL');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_AspNetUserClaims_UserId] ON [AspNetUserClaims] ([UserId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_AspNetUserLogins_UserId] ON [AspNetUserLogins] ([UserId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_AspNetUserRoles_RoleId] ON [AspNetUserRoles] ([RoleId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [EmailIndex] ON [AspNetUsers] ([NormalizedEmail]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UserNameIndex] ON [AspNetUsers] ([NormalizedUserName]) WHERE [NormalizedUserName] IS NOT NULL');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_Audit_At] ON [Audit] ([At]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_Audit_SchoolCode] ON [Audit] ([SchoolCode]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_OtpRequests_AllotmentId] ON [OtpRequests] ([AllotmentId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_OtpRequests_Status] ON [OtpRequests] ([Status]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Rounds_Year_Number] ON [Rounds] ([Year], [Number]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_Schools_District] ON [Schools] ([District]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_Schools_Division] ON [Schools] ([Division]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE INDEX [IX_Seats_SchoolCode] ON [Seats] ([SchoolCode]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Seats_Year_SchoolCode_MatrixNo] ON [Seats] ([Year], [SchoolCode], [MatrixNo]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_StudentFiles_AllotmentId_Kind] ON [StudentFiles] ([AllotmentId], [Kind]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221042950_Initial'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261221042950_Initial', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    ALTER TABLE [Rounds] ADD [District] nvarchar(60) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    ALTER TABLE [Rounds] ADD [Kind] int NOT NULL DEFAULT 0;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    ALTER TABLE [Allotments] ADD [KeaStudentId] int NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    ALTER TABLE [Allotments] ADD [OptionCount] int NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    ALTER TABLE [Allotments] ADD [OptionNo] int NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    ALTER TABLE [Allotments] ADD [Rank] int NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    ALTER TABLE [Allotments] ADD [WantsUpgrade] bit NOT NULL DEFAULT CAST(0 AS bit);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    CREATE TABLE [KeaStudents] (
        [Id] int NOT NULL IDENTITY,
        [Year] nvarchar(9) NOT NULL,
        [ApplicationNo] nvarchar(30) NOT NULL,
        [Rank] int NOT NULL,
        [Marks] decimal(7,2) NULL,
        [Name] nvarchar(150) NOT NULL,
        [Gender] nvarchar(1) NOT NULL,
        [DateOfBirth] date NULL,
        [Category] nvarchar(2) NOT NULL,
        [ScInternal] nvarchar(1) NULL,
        [SpecialClaim] nvarchar(3) NULL,
        [District] nvarchar(60) NOT NULL,
        [Taluk] nvarchar(60) NOT NULL,
        [ParentMobile] nvarchar(15) NULL,
        [Options] nvarchar(400) NOT NULL,
        [LastReason] nvarchar(40) NULL,
        [ImportedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_KeaStudents] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    CREATE INDEX [IX_Allotments_KeaStudentId] ON [Allotments] ([KeaStudentId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KeaStudents_Year_ApplicationNo] ON [KeaStudents] ([Year], [ApplicationNo]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    CREATE INDEX [IX_KeaStudents_Year_District] ON [KeaStudents] ([Year], [District]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KeaStudents_Year_Rank] ON [KeaStudents] ([Year], [Rank]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    ALTER TABLE [Allotments] ADD CONSTRAINT [FK_Allotments_KeaStudents_KeaStudentId] FOREIGN KEY ([KeaStudentId]) REFERENCES [KeaStudents] ([Id]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221084223_Allotment'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261221084223_Allotment', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    DROP INDEX [IX_KeaStudents_Year_Rank] ON [KeaStudents];
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    ALTER TABLE [Seats] ADD [ExtraReason] nvarchar(300) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    ALTER TABLE [Seats] ADD [IsExtra] bit NOT NULL DEFAULT CAST(0 AS bit);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    ALTER TABLE [Seats] ADD [OriginalCategory] nvarchar(2) NOT NULL DEFAULT N'';
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    ALTER TABLE [Seats] ADD [OriginalGender] nvarchar(1) NOT NULL DEFAULT N'';
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    ALTER TABLE [Seats] ADD [OriginalScInternal] nvarchar(1) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    UPDATE Seats SET OriginalCategory = Category, OriginalScInternal = ScInternal, OriginalGender = Gender;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    DECLARE @var0 sysname;
    SELECT @var0 = [d].[name]
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[KeaStudents]') AND [c].[name] = N'SpecialClaim');
    IF @var0 IS NOT NULL EXEC(N'ALTER TABLE [KeaStudents] DROP CONSTRAINT [' + @var0 + '];');
    ALTER TABLE [KeaStudents] ALTER COLUMN [SpecialClaim] nvarchar(40) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    ALTER TABLE [Allotments] ADD [SpecialApplicationId] int NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    CREATE TABLE [SpecialApplications] (
        [Id] int NOT NULL IDENTITY,
        [Year] nvarchar(9) NOT NULL,
        [ApplicationNo] nvarchar(30) NOT NULL,
        [ReceivedAt] datetime2 NOT NULL,
        [Name] nvarchar(150) NOT NULL,
        [Gender] nvarchar(1) NOT NULL,
        [DateOfBirth] date NULL,
        [Category] nvarchar(2) NOT NULL,
        [ScInternal] nvarchar(1) NULL,
        [Claims] nvarchar(40) NOT NULL,
        [District] nvarchar(60) NOT NULL,
        [Taluk] nvarchar(60) NOT NULL,
        [ParentMobile] nvarchar(15) NULL,
        [Options] nvarchar(400) NOT NULL,
        [KeaApplicationNo] nvarchar(30) NULL,
        [DocumentsVerified] bit NOT NULL,
        [LastReason] nvarchar(40) NULL,
        [ImportedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_SpecialApplications] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KeaStudents_Year_District_Rank] ON [KeaStudents] ([Year], [District], [Rank]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    CREATE INDEX [IX_Allotments_SpecialApplicationId] ON [Allotments] ([SpecialApplicationId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SpecialApplications_Year_ApplicationNo] ON [SpecialApplications] ([Year], [ApplicationNo]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    CREATE INDEX [IX_SpecialApplications_Year_District] ON [SpecialApplications] ([Year], [District]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    ALTER TABLE [Allotments] ADD CONSTRAINT [FK_Allotments_SpecialApplications_SpecialApplicationId] FOREIGN KEY ([SpecialApplicationId]) REFERENCES [SpecialApplications] ([Id]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221092810_GoRulesSpecialRegister'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261221092810_GoRulesSpecialRegister', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221135441_AdmissionStepsAndWaitingReasons'
)
BEGIN
    ALTER TABLE [Allotments] ADD [DraftStep] int NOT NULL DEFAULT 0;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221135441_AdmissionStepsAndWaitingReasons'
)
BEGIN
    ALTER TABLE [Allotments] ADD [ReportedOn] date NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221135441_AdmissionStepsAndWaitingReasons'
)
BEGIN
    ALTER TABLE [Allotments] ADD [WaitingNote] nvarchar(300) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221135441_AdmissionStepsAndWaitingReasons'
)
BEGIN
    ALTER TABLE [Allotments] ADD [WaitingReason] int NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221135441_AdmissionStepsAndWaitingReasons'
)
BEGIN
    ALTER TABLE [Allotments] ADD [WaitingReasonAt] datetime2 NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221135441_AdmissionStepsAndWaitingReasons'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261221135441_AdmissionStepsAndWaitingReasons', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221145804_ParentSms'
)
BEGIN
    CREATE TABLE [ParentMessages] (
        [Id] int NOT NULL IDENTITY,
        [AllotmentId] int NOT NULL,
        [Kind] int NOT NULL,
        [Mobile] nvarchar(10) NOT NULL,
        [Text] nvarchar(500) NOT NULL,
        [Status] int NOT NULL,
        [Tries] int NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [LastTryAt] datetime2 NULL,
        [SentAt] datetime2 NULL,
        [Error] nvarchar(200) NULL,
        CONSTRAINT [PK_ParentMessages] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ParentMessages_Allotments_AllotmentId] FOREIGN KEY ([AllotmentId]) REFERENCES [Allotments] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221145804_ParentSms'
)
BEGIN
    CREATE INDEX [IX_ParentMessages_AllotmentId_Kind] ON [ParentMessages] ([AllotmentId], [Kind]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221145804_ParentSms'
)
BEGIN
    CREATE INDEX [IX_ParentMessages_Status_LastTryAt] ON [ParentMessages] ([Status], [LastTryAt]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261221145804_ParentSms'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261221145804_ParentSms', N'8.0.11');
END;
GO

COMMIT;
GO


-- HMS baseline: schema + synthetic data of the original .NET 8 app. Run against an EMPTY database: sqlcmd -I -d <db> -i baseline-db.sql
-- ApplicationLog is created empty. Image files are not included.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO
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

CREATE TABLE [Role] (
    [Id] nvarchar(450) NOT NULL,
    [Name] nvarchar(256) NULL,
    [NormalizedName] nvarchar(256) NULL,
    [ConcurrencyStamp] nvarchar(max) NULL,
    CONSTRAINT [PK_Role] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [Users] (
    [Id] nvarchar(450) NOT NULL,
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
    [Name] nvarchar(max) NULL,
    [IsDeleted] bit NOT NULL,
    [RefreshToken] nvarchar(max) NULL,
    CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [AspNetRoleClaims] (
    [Id] int NOT NULL IDENTITY,
    [RoleId] nvarchar(450) NOT NULL,
    [ClaimType] nvarchar(max) NULL,
    [ClaimValue] nvarchar(max) NULL,
    CONSTRAINT [PK_AspNetRoleClaims] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_AspNetRoleClaims_Role_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [Role] ([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [AspNetUserClaims] (
    [Id] int NOT NULL IDENTITY,
    [UserId] nvarchar(450) NOT NULL,
    [ClaimType] nvarchar(max) NULL,
    [ClaimValue] nvarchar(max) NULL,
    CONSTRAINT [PK_AspNetUserClaims] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_AspNetUserClaims_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [AspNetUserLogins] (
    [LoginProvider] nvarchar(450) NOT NULL,
    [ProviderKey] nvarchar(450) NOT NULL,
    [ProviderDisplayName] nvarchar(max) NULL,
    [UserId] nvarchar(450) NOT NULL,
    CONSTRAINT [PK_AspNetUserLogins] PRIMARY KEY ([LoginProvider], [ProviderKey]),
    CONSTRAINT [FK_AspNetUserLogins_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [AspNetUserRoles] (
    [UserId] nvarchar(450) NOT NULL,
    [RoleId] nvarchar(450) NOT NULL,
    CONSTRAINT [PK_AspNetUserRoles] PRIMARY KEY ([UserId], [RoleId]),
    CONSTRAINT [FK_AspNetUserRoles_Role_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [Role] ([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_AspNetUserRoles_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [AspNetUserTokens] (
    [UserId] nvarchar(450) NOT NULL,
    [LoginProvider] nvarchar(450) NOT NULL,
    [Name] nvarchar(450) NOT NULL,
    [Value] nvarchar(max) NULL,
    CONSTRAINT [PK_AspNetUserTokens] PRIMARY KEY ([UserId], [LoginProvider], [Name]),
    CONSTRAINT [FK_AspNetUserTokens_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
);
GO

CREATE INDEX [IX_AspNetRoleClaims_RoleId] ON [AspNetRoleClaims] ([RoleId]);
GO

CREATE INDEX [IX_AspNetUserClaims_UserId] ON [AspNetUserClaims] ([UserId]);
GO

CREATE INDEX [IX_AspNetUserLogins_UserId] ON [AspNetUserLogins] ([UserId]);
GO

CREATE INDEX [IX_AspNetUserRoles_RoleId] ON [AspNetUserRoles] ([RoleId]);
GO

CREATE UNIQUE INDEX [RoleNameIndex] ON [Role] ([NormalizedName]) WHERE [NormalizedName] IS NOT NULL;
GO

CREATE INDEX [EmailIndex] ON [Users] ([NormalizedEmail]);
GO

CREATE UNIQUE INDEX [UserNameIndex] ON [Users] ([NormalizedUserName]) WHERE [NormalizedUserName] IS NOT NULL;
GO

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20201013154417_Initial', N'8.0.1');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [HotelRooms] (
    [Id] int NOT NULL IDENTITY,
    [Name] nvarchar(max) NOT NULL,
    [Occupancy] int NOT NULL,
    [RegularRate] decimal(18,2) NOT NULL,
    [Details] nvarchar(max) NOT NULL,
    [SqrFt] decimal(18,2) NOT NULL,
    [IsActive] bit NOT NULL,
    [IsBooked] bit NOT NULL,
    CONSTRAINT [PK_HotelRooms] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [HotelRoomImages] (
    [Id] int NOT NULL IDENTITY,
    [RoomId] int NOT NULL,
    [RoomImageUrl] nvarchar(max) NULL,
    CONSTRAINT [PK_HotelRoomImages] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_HotelRoomImages_HotelRooms_RoomId] FOREIGN KEY ([RoomId]) REFERENCES [HotelRooms] ([Id]) ON DELETE CASCADE
);
GO

CREATE INDEX [IX_HotelRoomImages_RoomId] ON [HotelRoomImages] ([RoomId]);
GO

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20201014110732_HotelRoomEntity', N'8.0.1');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [RoomOrderDetails] (
    [Id] int NOT NULL IDENTITY,
    [UserId] nvarchar(max) NULL,
    [StripeSessionId] nvarchar(max) NULL,
    [CheckInDate] datetime2 NOT NULL,
    [CheckOutDate] datetime2 NOT NULL,
    [TotalCost] bigint NOT NULL,
    [RoomId] int NOT NULL,
    [IsPaymentSuccessful] bit NOT NULL,
    CONSTRAINT [PK_RoomOrderDetails] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_RoomOrderDetails_HotelRooms_RoomId] FOREIGN KEY ([RoomId]) REFERENCES [HotelRooms] ([Id]) ON DELETE CASCADE
);
GO

CREATE INDEX [IX_RoomOrderDetails_RoomId] ON [RoomOrderDetails] ([RoomId]);
GO

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20201017155533_HotelRoomOrderDetails', N'8.0.1');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

DECLARE @var0 sysname;
SELECT @var0 = [d].[name]
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[RoomOrderDetails]') AND [c].[name] = N'UserId');
IF @var0 IS NOT NULL EXEC(N'ALTER TABLE [RoomOrderDetails] DROP CONSTRAINT [' + @var0 + '];');
ALTER TABLE [RoomOrderDetails] ALTER COLUMN [UserId] nvarchar(max) NOT NULL;
GO

DECLARE @var1 sysname;
SELECT @var1 = [d].[name]
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[RoomOrderDetails]') AND [c].[name] = N'StripeSessionId');
IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [RoomOrderDetails] DROP CONSTRAINT [' + @var1 + '];');
ALTER TABLE [RoomOrderDetails] ALTER COLUMN [StripeSessionId] nvarchar(max) NOT NULL;
GO

ALTER TABLE [HotelRooms] ADD [CreatedBy] nvarchar(max) NULL;
GO

ALTER TABLE [HotelRooms] ADD [CreatedDate] datetime2 NOT NULL DEFAULT '0001-01-01T00:00:00.0000000';
GO

ALTER TABLE [HotelRooms] ADD [DeletedBy] nvarchar(max) NULL;
GO

ALTER TABLE [HotelRooms] ADD [DeletedDate] datetime2 NOT NULL DEFAULT '0001-01-01T00:00:00.0000000';
GO

ALTER TABLE [HotelRooms] ADD [IsDeleted] bit NOT NULL DEFAULT CAST(0 AS bit);
GO

ALTER TABLE [HotelRooms] ADD [UpdatedBy] nvarchar(max) NULL;
GO

ALTER TABLE [HotelRooms] ADD [UpdatedDate] datetime2 NOT NULL DEFAULT '0001-01-01T00:00:00.0000000';
GO

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20201020115621_UpdateHotelRoomTable', N'8.0.1');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

ALTER TABLE [RoomOrderDetails] ADD [Email] nvarchar(max) NULL;
GO

ALTER TABLE [RoomOrderDetails] ADD [Name] nvarchar(max) NULL;
GO

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20201026074335_UpdateOrderDetails', N'8.0.1');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

ALTER TABLE [Users] ADD [FbUserId] nvarchar(max) NULL;
GO

ALTER TABLE [Users] ADD [UserType] int NOT NULL DEFAULT 0;
GO

DECLARE @var2 sysname;
SELECT @var2 = [d].[name]
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[RoomOrderDetails]') AND [c].[name] = N'Name');
IF @var2 IS NOT NULL EXEC(N'ALTER TABLE [RoomOrderDetails] DROP CONSTRAINT [' + @var2 + '];');
ALTER TABLE [RoomOrderDetails] ALTER COLUMN [Name] nvarchar(max) NOT NULL;
GO

DECLARE @var3 sysname;
SELECT @var3 = [d].[name]
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[RoomOrderDetails]') AND [c].[name] = N'Email');
IF @var3 IS NOT NULL EXEC(N'ALTER TABLE [RoomOrderDetails] DROP CONSTRAINT [' + @var3 + '];');
ALTER TABLE [RoomOrderDetails] ALTER COLUMN [Email] nvarchar(max) NOT NULL;
GO

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20201026110839_AddFacebookUser', N'8.0.1');
GO

COMMIT;
GO

INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'0c3997ea-0375-4418-9a88-7c5c02e89b60',N'unconfirmed@example.test',N'UNCONFIRMED@EXAMPLE.TEST',N'unconfirmed@example.test',N'UNCONFIRMED@EXAMPLE.TEST',0,N'AQAAAAIAAYagAAAAENLsNnHZdWK8544DviRfK98E0rDrfK3zFq8odegHLczks3y/xYJQ4oEOJedknGjlfw==',N'CF3DK4SF2VJAG74QGHARKA62UGFGTRD4',N'0f146f26-7d6c-45e2-aaab-cf6af3c979cc',N'5550100',1,0,NULL,1,0,N'Una Confirmed',0,NULL,NULL,1);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'2e377f8d-36f6-44cf-b9a8-e989a54b92e1',N'gone@example.test',N'GONE@EXAMPLE.TEST',N'gone@example.test',N'GONE@EXAMPLE.TEST',1,N'AQAAAAIAAYagAAAAEIVAbM+jknNuDEd0mf3eQxT78PRlMjz271cT72lyoE1SKkvusFy+NlPQvmn2Uw9hMw==',N'EPYC6QBEDVS6MLIBHJH2A7M2AIVKD6FZ',N'7cf73451-cd66-49ab-97d2-3ebace323f41',N'5550100',1,0,NULL,1,0,N'Del Eted',1,NULL,NULL,1);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'3e52abbb-72a3-4ec8-8404-a81e62add9f8',N'badrole@example.test',N'BADROLE@EXAMPLE.TEST',N'badrole@example.test',N'BADROLE@EXAMPLE.TEST',0,N'AQAAAAIAAYagAAAAEIT6jH7lN8R8lmkCGU19rX3HhY2hQeTW40F8UtWwu1egKYmzcN+5EqqxP2suubOtzw==',N'JYGDZT4D24EGPTAAJOVMQRR5OP6ZNXPM',N'a17c6c08-8214-4142-9898-a639d105aa6c',N'5550100',1,0,NULL,1,0,N'Bad Role',0,NULL,NULL,1);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'guest@example.test',N'GUEST@EXAMPLE.TEST',N'guest@example.test',N'GUEST@EXAMPLE.TEST',1,N'AQAAAAIAAYagAAAAEM/hYfwgpFMZbZLvby0DYdH/tJOXJr7YnBB4DMj0L5IbbG6eeVVlR75HF++QYkV1iA==',N'SZK365S2OOYE3ZTMBV6ZYEMO4KV5LWRF',N'2db4f136-ec31-421a-801b-14ef669ccdf3',N'5550100',1,0,NULL,1,0,N'Gina Guest',0,N'1ncLAZy+b44TIzYIGiAm8uTCvrHSWrybuEqRNkSZzwA=',NULL,1);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'684377a6-efc2-4e60-b538-82eb443efea4',N'uiguest@example.test',N'UIGUEST@EXAMPLE.TEST',N'uiguest@example.test',N'UIGUEST@EXAMPLE.TEST',0,N'AQAAAAIAAYagAAAAEGu2f519BxLlzw6gFcjgoBeP69f5WH3Wx/Cgaku5SY6M7mWytk27aRZzHiAAInLO2w==',N'L4MPHEYT65WPWTCQJNXNRDLGFDFYMNTJ',N'68cf5f02-48a5-4f00-84ba-b8e779c74850',N'5550102',1,0,NULL,1,0,N'Uma Uiguest',0,NULL,NULL,1);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'76f8e1d4-2244-4ba4-aae9-cfe6edb9f2a7',N'weak4@example.test',N'WEAK4@EXAMPLE.TEST',N'weak4@example.test',N'WEAK4@EXAMPLE.TEST',1,N'AQAAAAIAAYagAAAAEFwifn5ejReXV89hQlZ+i9G8w6mwSBnGGgNZlySlRuDYEboyh6xcqlKrEtxxL47H3A==',N'2RZ4RPIWXUEO5IMARWOYY2PFEIFRPHXQ',N'657c9fb4-3d43-4852-aba0-943a57250ebb',NULL,1,0,NULL,1,0,N'W',0,NULL,NULL,1);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'7f0d22e7-eb76-4131-9937-3a4c31790968',N'guest2@example.test',N'GUEST2@EXAMPLE.TEST',N'guest2@example.test',N'GUEST2@EXAMPLE.TEST',1,N'AQAAAAIAAYagAAAAEOXk/u8dckLAYl1sGZPalgzfUjYN2u3XiObq9XZ6ieaKELcIJvr0Di5m/czCXR1Hcw==',N'E7JYNY375HHOCNL7DY6ZBQDCJ5V6DSDY',N'4e3a047b-fab1-4b6d-a26d-abc24dbaae01',N'5550100',1,0,NULL,1,0,N'Gus Guest',0,N'v+M4mkDRB2+Jz49HRHfgtU5IhrlcDMr8fB9S7Ofi64A=',NULL,1);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'80828ef8-d4dd-48b4-a579-ba82724d3263',N'admin@example.test',N'ADMIN@EXAMPLE.TEST',N'admin@example.test',N'ADMIN@EXAMPLE.TEST',1,N'AQAAAAIAAYagAAAAEJPVNYuisAwHomHH9ZJOs7V5r6jP8ctTIEwM5Gu4OomZui6o2kXxU9HH4ny6nXobuQ==',N'J3HJ4TJNNR4QRSSE2RLTABWFZFENY6HX',N'4dab114c-94f0-4396-aced-cc6ea038d4be',N'5550100',1,0,NULL,1,0,N'Ada Admin',0,N'x9H8YE1wi/4QaF6SHpSO3B3HKZoPJxj0bZeE7N/fvWI=',NULL,1);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'995aaae6-00c2-4177-8a51-58f6538b818a',N'dev@example.test',N'DEV@EXAMPLE.TEST',N'dev@example.test',N'DEV@EXAMPLE.TEST',1,N'AQAAAAIAAYagAAAAEKrIfky8TW5TjtKos/1C8K6laa3ixuKMEWTLVXcLwOZT+FUPglc/fsiFFz9Ez03Q2w==',N'ZX3ZLUYRECX6KLCGVKW5SSD3THAY4PJV',N'a73a7d88-33ae-470b-88c1-dd387ed15f07',N'5550100',1,0,NULL,1,0,N'Devi Developer',0,N'DZwhCjs2w8bbCLv8X6AmWK6ePNuRuLD3iEJC1EFX9Yw=',NULL,1);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'9c64ad46-639f-49b7-b097-3b02349102fd',N'fay@example.test',N'FAY@EXAMPLE.TEST',N'fay@example.test',N'FAY@EXAMPLE.TEST',1,NULL,N'5NLMIB2UXLAHMU53SFJBVHJFSLB3UJQD',N'573074ee-064f-44a1-846c-74cd2bfa5166',NULL,1,0,NULL,1,0,N'Fay Social',0,N'I7OI63yWBjNbrLaXF+aHuiUAMyzLpQnylhtEE31+fEE=',N'1000001',2);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'b051e3cc-bf43-4022-8693-323565c7c35c',N'norole@example.test',N'NOROLE@EXAMPLE.TEST',N'norole@example.test',N'NOROLE@EXAMPLE.TEST',1,N'AQAAAAIAAYagAAAAEH6IqB7zIv+gj06gWxzIPmtTFvDZr7qntxV6ua5HSXPozPxZPhduwlUekoF/g7QEnw==',N'OAH3P6H6YZW4FQVKTQV2B2NCPKVSG245',N'f20e54d3-4249-40f0-abc6-21060568f4bf',N'5550100',1,0,NULL,1,0,N'No Role',0,N'AJv+a66IqgQJVruxTE1SLPP9KHomayBHPn9JM4wSDRw=',NULL,1);
INSERT INTO [Users] ([Id],[UserName],[NormalizedUserName],[Email],[NormalizedEmail],[EmailConfirmed],[PasswordHash],[SecurityStamp],[ConcurrencyStamp],[PhoneNumber],[PhoneNumberConfirmed],[TwoFactorEnabled],[LockoutEnd],[LockoutEnabled],[AccessFailedCount],[Name],[IsDeleted],[RefreshToken],[FbUserId],[UserType]) VALUES (N'b434262c-d291-4213-9cd4-061421642f70',N'selfmade@example.test',N'SELFMADE@EXAMPLE.TEST',N'selfmade@example.test',N'SELFMADE@EXAMPLE.TEST',0,N'AQAAAAIAAYagAAAAEFaq69LMPKNEuorq30qy8KPleSJziCBemddukduYhKxxkBJ+kjxEt35XF1XRCfUgxQ==',N'UJZWLP33AZQ5OC3JV7H2IFMS5CEFNSJH',N'b0525a35-794e-4f90-b37f-31bc21640157',N'5550101',1,0,NULL,1,0,N'Ola Selfmade',0,NULL,NULL,1);
GO
INSERT INTO [Role] ([Id],[Name],[NormalizedName],[ConcurrencyStamp]) VALUES (N'30240848-e739-47ab-b9ec-659a352fa3d3',N'User',N'USER',NULL);
INSERT INTO [Role] ([Id],[Name],[NormalizedName],[ConcurrencyStamp]) VALUES (N'8b1620de-a61e-4ca3-9579-92310caa0b71',N'Admin',N'ADMIN',NULL);
INSERT INTO [Role] ([Id],[Name],[NormalizedName],[ConcurrencyStamp]) VALUES (N'b8f5fff3-53ca-44dc-a737-8fb8f0cad66b',N'Developer',N'DEVELOPER',NULL);
GO
INSERT INTO [AspNetUserRoles] ([UserId],[RoleId]) VALUES (N'0c3997ea-0375-4418-9a88-7c5c02e89b60',N'30240848-e739-47ab-b9ec-659a352fa3d3');
INSERT INTO [AspNetUserRoles] ([UserId],[RoleId]) VALUES (N'2e377f8d-36f6-44cf-b9a8-e989a54b92e1',N'30240848-e739-47ab-b9ec-659a352fa3d3');
INSERT INTO [AspNetUserRoles] ([UserId],[RoleId]) VALUES (N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'30240848-e739-47ab-b9ec-659a352fa3d3');
INSERT INTO [AspNetUserRoles] ([UserId],[RoleId]) VALUES (N'684377a6-efc2-4e60-b538-82eb443efea4',N'30240848-e739-47ab-b9ec-659a352fa3d3');
INSERT INTO [AspNetUserRoles] ([UserId],[RoleId]) VALUES (N'76f8e1d4-2244-4ba4-aae9-cfe6edb9f2a7',N'30240848-e739-47ab-b9ec-659a352fa3d3');
INSERT INTO [AspNetUserRoles] ([UserId],[RoleId]) VALUES (N'7f0d22e7-eb76-4131-9937-3a4c31790968',N'30240848-e739-47ab-b9ec-659a352fa3d3');
INSERT INTO [AspNetUserRoles] ([UserId],[RoleId]) VALUES (N'9c64ad46-639f-49b7-b097-3b02349102fd',N'30240848-e739-47ab-b9ec-659a352fa3d3');
INSERT INTO [AspNetUserRoles] ([UserId],[RoleId]) VALUES (N'80828ef8-d4dd-48b4-a579-ba82724d3263',N'8b1620de-a61e-4ca3-9579-92310caa0b71');
INSERT INTO [AspNetUserRoles] ([UserId],[RoleId]) VALUES (N'b434262c-d291-4213-9cd4-061421642f70',N'8b1620de-a61e-4ca3-9579-92310caa0b71');
INSERT INTO [AspNetUserRoles] ([UserId],[RoleId]) VALUES (N'995aaae6-00c2-4177-8a51-58f6538b818a',N'b8f5fff3-53ca-44dc-a737-8fb8f0cad66b');
GO
SET IDENTITY_INSERT [HotelRooms] ON;
INSERT INTO [HotelRooms] ([Id],[Name],[Occupancy],[RegularRate],[Details],[SqrFt],[IsActive],[IsBooked],[CreatedBy],[CreatedDate],[DeletedBy],[DeletedDate],[IsDeleted],[UpdatedBy],[UpdatedDate]) VALUES (1,N'Blue Room',2,110.00,N'Fake seaside room',250.00,1,1,N'80828ef8-d4dd-48b4-a579-ba82724d3263','2026-12-23T00:34:49.9624505',NULL,'0001-01-01T00:00:00.0000000',0,NULL,'2026-12-23T00:36:08.8674502');
INSERT INTO [HotelRooms] ([Id],[Name],[Occupancy],[RegularRate],[Details],[SqrFt],[IsActive],[IsBooked],[CreatedBy],[CreatedDate],[DeletedBy],[DeletedDate],[IsDeleted],[UpdatedBy],[UpdatedDate]) VALUES (2,N'Green Room',3,120.50,N'Fake garden room',300.00,1,1,N'80828ef8-d4dd-48b4-a579-ba82724d3263','2026-12-23T00:35:10.8434350',NULL,'0001-01-01T00:00:00.0000000',0,NULL,'0001-01-01T00:00:00.0000000');
INSERT INTO [HotelRooms] ([Id],[Name],[Occupancy],[RegularRate],[Details],[SqrFt],[IsActive],[IsBooked],[CreatedBy],[CreatedDate],[DeletedBy],[DeletedDate],[IsDeleted],[UpdatedBy],[UpdatedDate]) VALUES (3,N'Negative Room',-1,-50.00,N'bad values',0.00,1,0,N'80828ef8-d4dd-48b4-a579-ba82724d3263','2026-12-23T00:35:21.7932368',N'80828ef8-d4dd-48b4-a579-ba82724d3263','2026-12-23T00:36:40.2834958',1,NULL,'0001-01-01T00:00:00.0000000');
INSERT INTO [HotelRooms] ([Id],[Name],[Occupancy],[RegularRate],[Details],[SqrFt],[IsActive],[IsBooked],[CreatedBy],[CreatedDate],[DeletedBy],[DeletedDate],[IsDeleted],[UpdatedBy],[UpdatedDate]) VALUES (4,N'Injected Room',9,1.00,N'created via order',1.00,1,0,NULL,'2026-12-23T00:38:42.6910767',NULL,'0001-01-01T00:00:00.0000000',0,NULL,'0001-01-01T00:00:00.0000000');
INSERT INTO [HotelRooms] ([Id],[Name],[Occupancy],[RegularRate],[Details],[SqrFt],[IsActive],[IsBooked],[CreatedBy],[CreatedDate],[DeletedBy],[DeletedDate],[IsDeleted],[UpdatedBy],[UpdatedDate]) VALUES (5,N'Plain Room',2,80.00,N'Fake room without images',180.00,1,0,NULL,'2026-12-23T00:39:07.3633333',NULL,'0001-01-01T00:00:00.0000000',0,NULL,'0001-01-01T00:00:00.0000000');
INSERT INTO [HotelRooms] ([Id],[Name],[Occupancy],[RegularRate],[Details],[SqrFt],[IsActive],[IsBooked],[CreatedBy],[CreatedDate],[DeletedBy],[DeletedDate],[IsDeleted],[UpdatedBy],[UpdatedDate]) VALUES (6,N'Closed Room',1,60.00,N'Fake inactive room',120.00,0,0,NULL,'2026-12-23T00:39:07.3633333',NULL,'0001-01-01T00:00:00.0000000',0,NULL,'0001-01-01T00:00:00.0000000');
INSERT INTO [HotelRooms] ([Id],[Name],[Occupancy],[RegularRate],[Details],[SqrFt],[IsActive],[IsBooked],[CreatedBy],[CreatedDate],[DeletedBy],[DeletedDate],[IsDeleted],[UpdatedBy],[UpdatedDate]) VALUES (7,N'Taken Room',4,200.00,N'Fake booked-flag room',400.00,1,1,NULL,'2026-12-23T00:39:07.3633333',NULL,'0001-01-01T00:00:00.0000000',0,NULL,'0001-01-01T00:00:00.0000000');
SET IDENTITY_INSERT [HotelRooms] OFF;
GO
SET IDENTITY_INSERT [HotelRoomImages] ON;
INSERT INTO [HotelRoomImages] ([Id],[RoomId],[RoomImageUrl]) VALUES (3,2,N'https://localhost:44314/RoomImages/f7a2dd4f-e6b3-4942-8b49-1e2717eba65c.png');
INSERT INTO [HotelRoomImages] ([Id],[RoomId],[RoomImageUrl]) VALUES (4,3,N'https://localhost:44314/RoomImages/7f67b415-e43e-457e-8210-76cc4ab0000b.png');
INSERT INTO [HotelRoomImages] ([Id],[RoomId],[RoomImageUrl]) VALUES (9,1,N'https://localhost:44314/RoomImages/a7c3e0e8-d63e-45da-8e88-1b14a8ba2a62.png');
INSERT INTO [HotelRoomImages] ([Id],[RoomId],[RoomImageUrl]) VALUES (10,1,N'https://localhost:44314/RoomImages/742154fa-6995-4829-b3f0-142248e9c4aa.png');
INSERT INTO [HotelRoomImages] ([Id],[RoomId],[RoomImageUrl]) VALUES (11,6,N'https://localhost:44314/RoomImages/f7a2dd4f-e6b3-4942-8b49-1e2717eba65c.png');
INSERT INTO [HotelRoomImages] ([Id],[RoomId],[RoomImageUrl]) VALUES (12,7,N'https://localhost:44314/RoomImages/f7a2dd4f-e6b3-4942-8b49-1e2717eba65c.png');
SET IDENTITY_INSERT [HotelRoomImages] OFF;
GO
SET IDENTITY_INSERT [RoomOrderDetails] ON;
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (1,N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'cs_test_fake_api','2027-01-10T00:00:00.0000000','2027-01-13T00:00:00.0000000',330,1,1,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (2,N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'cs_test_fake_api','2027-01-10T00:00:00.0000000','2027-01-13T00:00:00.0000000',330,1,0,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (3,N'7f0d22e7-eb76-4131-9937-3a4c31790968',N'cs_test_fake_tamper','2020-01-05T00:00:00.0000000','2020-01-02T00:00:00.0000000',1,1,1,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (6,N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'cs_test_fake_nested','2027-01-10T00:00:00.0000000','2027-01-13T00:00:00.0000000',330,4,0,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (7,N'nobody',N'cs_test_fake_inactive','2027-02-01T00:00:00.0000000','2027-02-02T00:00:00.0000000',60,6,0,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (8,N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'cs_test_fake_stubbed','2027-03-01T00:00:00.0000000','2027-03-11T00:00:00.0000000',1100,1,0,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (9,N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'cs_test_fake_stubbed','2027-03-01T00:00:00.0000000','2027-03-11T00:00:00.0000000',1100,1,0,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (10,N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'cs_test_fake_stubbed','2027-03-01T00:00:00.0000000','2027-03-04T00:00:00.0000000',330,1,1,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (13,N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'cs_test_fake_past_paid','2025-05-01T00:00:00.0000000','2025-05-04T00:00:00.0000000',330,1,1,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (14,N'7f0d22e7-eb76-4131-9937-3a4c31790968',N'cs_test_fake_past_unpaid','2025-06-10T00:00:00.0000000','2025-06-12T00:00:00.0000000',241,2,0,N'guest2@example.test',N'Gus Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (15,N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'cs_test_fake_ends_today','2026-12-21T00:00:00.0000000','2026-12-23T00:00:00.0000000',160,5,1,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (16,N'7f0d22e7-eb76-4131-9937-3a4c31790968',N'cs_test_fake_in_house','2026-12-22T00:00:00.0000000','2026-12-26T00:00:00.0000000',320,5,1,N'guest2@example.test',N'Gus Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (17,N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'cs_test_fake_overlap_a','2027-05-10T00:00:00.0000000','2027-05-14T00:00:00.0000000',482,2,1,N'guest@example.test',N'Gina Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (18,N'7f0d22e7-eb76-4131-9937-3a4c31790968',N'cs_test_fake_overlap_b','2027-05-12T00:00:00.0000000','2027-05-15T00:00:00.0000000',362,2,1,N'guest2@example.test',N'Gus Guest');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (19,N'9c64ad46-639f-49b7-b097-3b02349102fd',N'cs_test_fake_fb','2027-06-01T00:00:00.0000000','2027-06-03T00:00:00.0000000',160,5,1,N'fay@example.test',N'Fay Social');
INSERT INTO [RoomOrderDetails] ([Id],[UserId],[StripeSessionId],[CheckInDate],[CheckOutDate],[TotalCost],[RoomId],[IsPaymentSuccessful],[Email],[Name]) VALUES (20,N'615ee723-8857-4d9b-a1e8-9d77511f888b',N'cs_test_fake_inactive_room','2027-07-01T00:00:00.0000000','2027-07-02T00:00:00.0000000',60,6,1,N'guest@example.test',N'Gina Guest');
SET IDENTITY_INSERT [RoomOrderDetails] OFF;
GO
CREATE TABLE [ApplicationLog] ([Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ApplicationLog] PRIMARY KEY, [Message] nvarchar(max) NULL, [MessageTemplate] nvarchar(max) NULL, [Level] nvarchar(max) NULL, [TimeStamp] datetime NULL, [Exception] nvarchar(max) NULL, [Properties] nvarchar(max) NULL);
GO

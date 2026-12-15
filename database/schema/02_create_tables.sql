/* =====================================================================
   HighPerformanceGrid - 02: normalized source tables + RegistrationGrid
   ---------------------------------------------------------------------
   Design rules followed:
   - BIGINT identity keys (future-proof for 10M+ rows and high-fan-out
     child/transaction volumes).
   - No uniqueness rules beyond primary keys (per spec: "do not impose
     unnecessary uniqueness rules"). Only RegistrationId is a unique
     grid identity (PK of RegistrationGrid, 1:1 with registrations).
   - RegistrationGrid is a DENORMALIZED READ MODEL: one row per
     RegistrationId, names denormalized for display/sort, and child
     counts / transaction totals maintained as INDEPENDENT aggregates
     (never via joined aggregates that multiply rows).
   - RegistrationGrid deliberately has NO foreign keys: it is a derived
     read model maintained transactionally by the same code paths that
     write the source tables (Phase 4). Skipping FK enforcement on the
     read model avoids extra write cost and cascade surprises;
     consistency is guaranteed by transactional maintenance + tests.
   ===================================================================== */

USE HighPerformanceGrid;
GO

/* ------------------------- Category ------------------------- */
IF OBJECT_ID(N'dbo.Category', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Category
    (
        CategoryId   BIGINT IDENTITY(1,1) NOT NULL,
        Name         NVARCHAR(100)  NOT NULL,
        Description  NVARCHAR(500)  NULL,
        IsActive     BIT           NOT NULL CONSTRAINT DF_Category_IsActive     DEFAULT (1),
        CreatedAtUtc DATETIME2(3)  NOT NULL CONSTRAINT DF_Category_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
        UpdatedAtUtc DATETIME2(3)  NULL,
        CONSTRAINT PK_Category PRIMARY KEY CLUSTERED (CategoryId)
    );
END
GO

/* ------------------------ Organization ---------------------- */
IF OBJECT_ID(N'dbo.Organization', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Organization
    (
        OrganizationId BIGINT IDENTITY(1,1) NOT NULL,
        Name           NVARCHAR(200)  NOT NULL,
        Region         NVARCHAR(50)   NULL,
        IsActive       BIT           NOT NULL CONSTRAINT DF_Organization_IsActive     DEFAULT (1),
        CreatedAtUtc   DATETIME2(3)  NOT NULL CONSTRAINT DF_Organization_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
        UpdatedAtUtc   DATETIME2(3)  NULL,
        CONSTRAINT PK_Organization PRIMARY KEY CLUSTERED (OrganizationId)
    );
END
GO

/* -------------------------- Provider ------------------------ */
IF OBJECT_ID(N'dbo.Provider', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Provider
    (
        ProviderId   BIGINT IDENTITY(1,1) NOT NULL,
        Name         NVARCHAR(200)  NOT NULL,
        Specialty    NVARCHAR(50)   NULL,
        IsActive     BIT           NOT NULL CONSTRAINT DF_Provider_IsActive     DEFAULT (1),
        CreatedAtUtc DATETIME2(3)  NOT NULL CONSTRAINT DF_Provider_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
        UpdatedAtUtc DATETIME2(3)  NULL,
        CONSTRAINT PK_Provider PRIMARY KEY CLUSTERED (ProviderId)
    );
END
GO

/* --------------------- OrganizationProvider ------------------ */
/* M:N between Organization and Provider. No unique(OrgId, ProviderId)
   constraint on purpose (spec: no unnecessary uniqueness rules).      */
IF OBJECT_ID(N'dbo.OrganizationProvider', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.OrganizationProvider
    (
        OrganizationProviderId BIGINT IDENTITY(1,1) NOT NULL,
        OrganizationId         BIGINT        NOT NULL,
        ProviderId             BIGINT        NOT NULL,
        AssignedAtUtc          DATETIME2(3)  NOT NULL CONSTRAINT DF_OrganizationProvider_AssignedAtUtc DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_OrganizationProvider PRIMARY KEY CLUSTERED (OrganizationProviderId),
        CONSTRAINT FK_OrganizationProvider_Organization
            FOREIGN KEY (OrganizationId) REFERENCES dbo.Organization (OrganizationId),
        CONSTRAINT FK_OrganizationProvider_Provider
            FOREIGN KEY (ProviderId) REFERENCES dbo.Provider (ProviderId)
    );
END
GO

/* -------------------------- MainEntity ---------------------- */
IF OBJECT_ID(N'dbo.MainEntity', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MainEntity
    (
        MainEntityId      BIGINT IDENTITY(1,1) NOT NULL,
        Name              NVARCHAR(200)  NOT NULL,
        CategoryId        BIGINT        NOT NULL,
        ExternalReference NVARCHAR(100)  NULL,
        CreatedAtUtc      DATETIME2(3)  NOT NULL CONSTRAINT DF_MainEntity_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
        UpdatedAtUtc      DATETIME2(3)  NULL,
        CONSTRAINT PK_MainEntity PRIMARY KEY CLUSTERED (MainEntityId),
        CONSTRAINT FK_MainEntity_Category
            FOREIGN KEY (CategoryId) REFERENCES dbo.Category (CategoryId)
    );
END
GO

/* --------------------- MainEntityRegistration ---------------- */
/* The registration table. RegistrationId is the unique grid identity.
   ProviderId is nullable: a registration MAY have an assigned provider.
   One MainEntity can have registrations with different Organizations.  */
IF OBJECT_ID(N'dbo.MainEntityRegistration', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MainEntityRegistration
    (
        RegistrationId     BIGINT IDENTITY(1,1) NOT NULL,
        MainEntityId       BIGINT        NOT NULL,
        OrganizationId     BIGINT        NOT NULL,
        ProviderId         BIGINT        NULL,
        Status             NVARCHAR(30)  NOT NULL,
        RegistrationDate   DATETIME2(3)  NOT NULL,
        Notes              NVARCHAR(500) NULL,
        CreatedAtUtc       DATETIME2(3)  NOT NULL CONSTRAINT DF_MainEntityRegistration_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
        UpdatedAtUtc       DATETIME2(3)  NULL,
        CONSTRAINT PK_MainEntityRegistration PRIMARY KEY CLUSTERED (RegistrationId),
        CONSTRAINT FK_MainEntityRegistration_MainEntity
            FOREIGN KEY (MainEntityId) REFERENCES dbo.MainEntity (MainEntityId),
        CONSTRAINT FK_MainEntityRegistration_Organization
            FOREIGN KEY (OrganizationId) REFERENCES dbo.Organization (OrganizationId),
        CONSTRAINT FK_MainEntityRegistration_Provider
            FOREIGN KEY (ProviderId) REFERENCES dbo.Provider (ProviderId)
    );
END
GO

/* ------------------------- ChildRecord ---------------------- */
/* One-to-many from MainEntity. Kept OUT of any grid join - the grid
   shows ChildCount as an independently maintained aggregate.        */
IF OBJECT_ID(N'dbo.ChildRecord', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ChildRecord
    (
        ChildRecordId  BIGINT IDENTITY(1,1) NOT NULL,
        MainEntityId   BIGINT        NOT NULL,
        ChildType      NVARCHAR(50)   NULL,
        Description    NVARCHAR(300)  NULL,
        Amount         DECIMAL(18,2) NOT NULL CONSTRAINT DF_ChildRecord_Amount DEFAULT (0),
        RecordedAtUtc  DATETIME2(3)  NOT NULL CONSTRAINT DF_ChildRecord_RecordedAtUtc DEFAULT SYSUTCDATETIME(),
        CreatedAtUtc   DATETIME2(3)  NOT NULL CONSTRAINT DF_ChildRecord_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
        UpdatedAtUtc   DATETIME2(3)  NULL,
        CONSTRAINT PK_ChildRecord PRIMARY KEY CLUSTERED (ChildRecordId),
        CONSTRAINT FK_ChildRecord_MainEntity
            FOREIGN KEY (MainEntityId) REFERENCES dbo.MainEntity (MainEntityId)
    );
END
GO

/* ----------------------- TransactionRecord ------------------ */
/* One-to-many from MainEntity. Same rule: never joined into the grid;
   TransactionTotal is an independently maintained aggregate.          */
IF OBJECT_ID(N'dbo.TransactionRecord', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TransactionRecord
    (
        TransactionRecordId BIGINT IDENTITY(1,1) NOT NULL,
        MainEntityId        BIGINT        NOT NULL,
        TransactionType     NVARCHAR(50)  NOT NULL,
        Amount              DECIMAL(18,2) NOT NULL,
        TransactionDate     DATETIME2(3)  NOT NULL,
        Reference           NVARCHAR(50)  NULL,
        CreatedAtUtc        DATETIME2(3)  NOT NULL CONSTRAINT DF_TransactionRecord_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
        UpdatedAtUtc        DATETIME2(3)  NULL,
        CONSTRAINT PK_TransactionRecord PRIMARY KEY CLUSTERED (TransactionRecordId),
        CONSTRAINT FK_TransactionRecord_MainEntity
            FOREIGN KEY (MainEntityId) REFERENCES dbo.MainEntity (MainEntityId)
    );
END
GO

/* ----------------------- RegistrationGrid -------------------- */
/* Denormalized read model. EXACTLY ONE ROW per RegistrationId.
   ChildCount / TransactionTotal are maintained transactionally.
   No FKs by design (see header comment).                            */
IF OBJECT_ID(N'dbo.RegistrationGrid', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.RegistrationGrid
    (
        RegistrationId    BIGINT        NOT NULL,
        MainEntityId      BIGINT        NOT NULL,
        OrganizationId    BIGINT        NOT NULL,
        ProviderId        BIGINT        NULL,
        CategoryId        BIGINT        NOT NULL,
        MainEntityName    NVARCHAR(200) NOT NULL,
        CategoryName      NVARCHAR(100) NOT NULL,
        OrganizationName  NVARCHAR(200) NOT NULL,
        ProviderName      NVARCHAR(200) NULL,
        Status            NVARCHAR(30)  NOT NULL,
        RegistrationDate  DATETIME2(3)  NOT NULL,
        ChildCount        INT           NOT NULL CONSTRAINT DF_RegistrationGrid_ChildCount      DEFAULT (0),
        TransactionTotal  DECIMAL(18,2) NOT NULL CONSTRAINT DF_RegistrationGrid_TransactionTotal DEFAULT (0),
        LastUpdatedUtc    DATETIME2(3)  NOT NULL CONSTRAINT DF_RegistrationGrid_LastUpdatedUtc  DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_RegistrationGrid PRIMARY KEY CLUSTERED (RegistrationId)
    );
END
GO
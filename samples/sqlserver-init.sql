-- Local development only. Creates the database and the Service Broker objects the SQL Server samples use.
-- Chatter.MessageBrokers.SqlServiceBroker provisions nothing; the change feed migration creates its own objects.
IF DB_ID(N'ChatterSamples') IS NULL
    CREATE DATABASE [ChatterSamples];
GO

IF EXISTS (SELECT 1 FROM sys.databases WHERE name = N'ChatterSamples' AND is_broker_enabled = 0)
    ALTER DATABASE [ChatterSamples] SET ENABLE_BROKER WITH ROLLBACK IMMEDIATE;
GO

USE [ChatterSamples];
GO

IF NOT EXISTS (SELECT 1 FROM sys.service_message_types WHERE name = N'//Chatter/BrokeredMessage')
    CREATE MESSAGE TYPE [//Chatter/BrokeredMessage] VALIDATION = NONE;
-- [DEFAULT] is listed because the change feed reuses this contract and its trigger sends DEFAULT messages.
IF NOT EXISTS (SELECT 1 FROM sys.service_contracts WHERE name = N'//Chatter')
    CREATE CONTRACT [//Chatter] ([//Chatter/BrokeredMessage] SENT BY ANY, [DEFAULT] SENT BY ANY);

IF OBJECT_ID(N'dbo.Samples_Orders_Initiator_Queue', 'SQ') IS NULL
    CREATE QUEUE [dbo].[Samples_Orders_Initiator_Queue];
IF NOT EXISTS (SELECT 1 FROM sys.services WHERE name = N'Samples_Orders_Initiator_Service')
    CREATE SERVICE [Samples_Orders_Initiator_Service] ON QUEUE [dbo].[Samples_Orders_Initiator_Queue] ([//Chatter]);

IF OBJECT_ID(N'dbo.Samples_Orders_Queue', 'SQ') IS NULL
    CREATE QUEUE [dbo].[Samples_Orders_Queue] WITH POISON_MESSAGE_HANDLING (STATUS = OFF);
IF NOT EXISTS (SELECT 1 FROM sys.services WHERE name = N'Samples_Orders_Service')
    CREATE SERVICE [Samples_Orders_Service] ON QUEUE [dbo].[Samples_Orders_Queue] ([//Chatter]);

IF OBJECT_ID(N'dbo.Samples_Orders_DeadLetter_Queue', 'SQ') IS NULL
    CREATE QUEUE [dbo].[Samples_Orders_DeadLetter_Queue];
IF NOT EXISTS (SELECT 1 FROM sys.services WHERE name = N'Samples_Orders_DeadLetter_Service')
    CREATE SERVICE [Samples_Orders_DeadLetter_Service] ON QUEUE [dbo].[Samples_Orders_DeadLetter_Queue] ([//Chatter]);

IF OBJECT_ID(N'dbo.Samples_Shipments_Queue', 'SQ') IS NULL
    CREATE QUEUE [dbo].[Samples_Shipments_Queue] WITH POISON_MESSAGE_HANDLING (STATUS = OFF);
IF NOT EXISTS (SELECT 1 FROM sys.services WHERE name = N'Samples_Shipments_Service')
    CREATE SERVICE [Samples_Shipments_Service] ON QUEUE [dbo].[Samples_Shipments_Queue] ([//Chatter]);

-- The change feed watches this table. It needs a primary key.
IF OBJECT_ID(N'dbo.Orders', 'U') IS NULL
    CREATE TABLE [dbo].[Orders] (
        [Id] INT IDENTITY PRIMARY KEY,
        [CustomerId] NVARCHAR(100) NOT NULL,
        [Total] DECIMAL(18, 2) NOT NULL
    );

-- The EF Core sample's table. A real application creates it with its own migrations.
IF OBJECT_ID(N'dbo.Shipments', 'U') IS NULL
    CREATE TABLE [dbo].[Shipments] (
        [Id] UNIQUEIDENTIFIER PRIMARY KEY,
        [OrderId] NVARCHAR(MAX) NOT NULL
    );

-- The Inbox and Outbox tables the EF Core sample maps with InboxMessageConfiguration and OutboxMessageConfiguration.
IF OBJECT_ID(N'dbo.InboxMessage', 'U') IS NULL
    CREATE TABLE [dbo].[InboxMessage] (
        [MessageId] NVARCHAR(450) NOT NULL PRIMARY KEY,
        [ReceivedByInboxAtUtc] DATETIME2 NULL
    );

IF OBJECT_ID(N'dbo.OutboxMessage', 'U') IS NULL
    CREATE TABLE [dbo].[OutboxMessage] (
        [Id] INT IDENTITY PRIMARY KEY,
        [MessageId] NVARCHAR(MAX) NOT NULL,
        [Destination] NVARCHAR(MAX) NOT NULL,
        [MessageContext] NVARCHAR(MAX) NOT NULL,
        [MessageBody] NVARCHAR(MAX) NOT NULL,
        [MessageContentType] NVARCHAR(MAX) NOT NULL,
        [SentToOutboxAtUtc] DATETIME2 NOT NULL,
        [ProcessedFromOutboxAtUtc] DATETIME2 NULL,
        [BatchId] UNIQUEIDENTIFIER NOT NULL,
        [DispatchAttempts] INT NOT NULL DEFAULT 0,
        [NextAttemptAtUtc] DATETIME2 NULL
    );
GO

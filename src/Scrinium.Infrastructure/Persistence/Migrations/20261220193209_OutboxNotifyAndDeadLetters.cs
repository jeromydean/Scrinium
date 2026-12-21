using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class OutboxNotifyAndDeadLetters : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      // Wakes listening Workers (PostgresNotifySignal) when deliveries are written. Once per statement,
      // and PostgreSQL folds identical notifications of one transaction into one, sent at commit.
      migrationBuilder.Sql("""
        CREATE FUNCTION outbox_notify() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
          PERFORM pg_notify('scrinium_outbox', '');
          RETURN NULL;
        END;
        $$;

        CREATE TRIGGER "OutboxDeliveries_Notify"
        AFTER INSERT ON "OutboxDeliveries"
        FOR EACH STATEMENT EXECUTE FUNCTION outbox_notify();
        """);

      // Deliveries no Worker claims any more. 5 is OutboxDispatcher.MaxAttempts when this was written;
      // a later change to that constant needs a migration that recreates the view.
      migrationBuilder.Sql("""
        CREATE VIEW outbox_dead_letters AS
        SELECT m."Id" AS message_id,
               m."Type" AS type,
               m."Payload" AS payload,
               d."Consumer" AS consumer,
               d."Attempts" AS attempts,
               d."LastError" AS last_error,
               m."CreatedAt" AS created_at
        FROM "OutboxDeliveries" AS d
        JOIN "OutboxMessages" AS m ON m."Id" = d."MessageId"
        WHERE d."ProcessedAt" IS NULL AND d."Attempts" >= 5;
        """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.Sql("""
        DROP VIEW IF EXISTS outbox_dead_letters;
        DROP TRIGGER IF EXISTS "OutboxDeliveries_Notify" ON "OutboxDeliveries";
        DROP FUNCTION IF EXISTS outbox_notify();
        """);
    }
  }
}
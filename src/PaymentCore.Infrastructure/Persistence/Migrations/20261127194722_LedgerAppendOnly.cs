using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LedgerAppendOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The ledger is append-only. Corrections are made by posting a
            // reversing entry, never by editing history. The database enforces
            // this so that no code path, script or manual session can break it.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION reject_ledger_mutation() RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'Ledger table % is append-only', TG_TABLE_NAME
                        USING ERRCODE = 'restrict_violation';
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER trg_journal_entries_append_only
                    BEFORE UPDATE OR DELETE ON journal_entries
                    FOR EACH ROW EXECUTE FUNCTION reject_ledger_mutation();

                CREATE TRIGGER trg_journal_lines_append_only
                    BEFORE UPDATE OR DELETE ON journal_lines
                    FOR EACH ROW EXECUTE FUNCTION reject_ledger_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER trg_journal_lines_append_only ON journal_lines;
                DROP TRIGGER trg_journal_entries_append_only ON journal_entries;
                DROP FUNCTION reject_ledger_mutation();
                """);
        }
    }
}

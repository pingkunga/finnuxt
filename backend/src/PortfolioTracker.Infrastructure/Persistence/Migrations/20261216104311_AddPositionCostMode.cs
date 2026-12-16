using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioTracker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPositionCostMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // average_cost is kept (see AddPositionTotalCost). A database that already ran the earlier version of that
            // migration has dropped it, so add it back only when it is missing, then fill the gaps from total / quantity.
            migrationBuilder.Sql("ALTER TABLE positions ADD COLUMN IF NOT EXISTS average_cost numeric(18,6) NULL;");
            migrationBuilder.Sql(
                "UPDATE positions SET average_cost = ROUND(total_cost / quantity, 6) " +
                "WHERE average_cost IS NULL AND quantity IS NOT NULL AND quantity > 0 AND total_cost IS NOT NULL;");

            migrationBuilder.AddColumn<bool>(
                name: "is_cost_manual",
                table: "positions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "manual_total_cost",
                table: "positions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            // Rows the user had adjusted (total differs from the system value) become Manual and remember that total.
            migrationBuilder.Sql(
                "UPDATE positions SET is_cost_manual = TRUE, manual_total_cost = total_cost " +
                "WHERE total_cost IS NOT NULL AND calc_total_cost IS NOT NULL AND total_cost <> calc_total_cost;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_cost_manual",
                table: "positions");

            migrationBuilder.DropColumn(
                name: "manual_total_cost",
                table: "positions");
        }
    }
}

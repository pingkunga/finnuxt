using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioTracker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPositionTotalCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "total_cost",
                table: "positions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            // Backfill: total cost = quantity x average cost, rounded to the satang.
            migrationBuilder.Sql(
                "UPDATE positions SET total_cost = ROUND(quantity * average_cost, 2) " +
                "WHERE quantity IS NOT NULL AND average_cost IS NOT NULL;");

            // average_cost is intentionally kept: it stays a real, maintained column (typed average cost / derived average).
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "total_cost",
                table: "positions");
        }
    }
}

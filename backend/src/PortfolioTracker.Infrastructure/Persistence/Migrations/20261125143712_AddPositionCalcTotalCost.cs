using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioTracker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPositionCalcTotalCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "calc_total_cost",
                table: "positions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            // Existing rows: calc = total, i.e. nothing counts as adjusted.
            migrationBuilder.Sql("UPDATE positions SET calc_total_cost = total_cost WHERE total_cost IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "calc_total_cost",
                table: "positions");
        }
    }
}

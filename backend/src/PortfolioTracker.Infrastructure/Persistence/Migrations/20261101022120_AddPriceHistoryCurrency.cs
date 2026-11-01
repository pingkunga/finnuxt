using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioTracker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPriceHistoryCurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "price_history",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            // Rows stored before this column existed came from Thai symbols (.BK); other symbols stay unknown.
            migrationBuilder.Sql("UPDATE price_history SET currency = 'THB' WHERE symbol LIKE '%.BK';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "currency",
                table: "price_history");
        }
    }
}

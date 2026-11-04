using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioTracker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGoldPurchases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gold_purchases",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purchase_date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount_paid = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    price_per_baht = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    grams = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    external_ref = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gold_purchases", x => x.id);
                    table.ForeignKey(
                        name: "fk_gold_purchases_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_gold_purchases_transactions_transaction_id",
                        column: x => x.transaction_id,
                        principalTable: "transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_gold_purchases_asset_id",
                table: "gold_purchases",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_gold_purchases_transaction_id",
                table: "gold_purchases",
                column: "transaction_id");

            migrationBuilder.CreateIndex(
                name: "ix_gold_purchases_user_id_asset_id_purchase_date",
                table: "gold_purchases",
                columns: new[] { "user_id", "asset_id", "purchase_date" });

            migrationBuilder.CreateIndex(
                name: "ix_gold_purchases_user_id_external_ref",
                table: "gold_purchases",
                columns: new[] { "user_id", "external_ref" },
                unique: true,
                filter: "external_ref IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "gold_purchases");
        }
    }
}

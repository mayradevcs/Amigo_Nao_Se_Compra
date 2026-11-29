using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmigoNcompra_api.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS "Cities" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_Cities" PRIMARY KEY AUTOINCREMENT,
                    "Name" TEXT NOT NULL,
                    "NormalizedName" TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS "Ongs" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_Ongs" PRIMARY KEY,
                    "Name" TEXT NOT NULL,
                    "City" TEXT NOT NULL,
                    "NormalizedCity" TEXT NOT NULL,
                    "Website" TEXT NULL,
                    "Contact" TEXT NOT NULL,
                    "Activities" INTEGER NOT NULL,
                    "About" TEXT NOT NULL,
                    "Photo" TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS "Pets" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_Pets" PRIMARY KEY,
                    "Name" TEXT NOT NULL,
                    "Photo" TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_Cities_NormalizedName" ON "Cities" ("NormalizedName");
                CREATE INDEX IF NOT EXISTS "IX_Ongs_City" ON "Ongs" ("City");
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Ongs_Contact" ON "Ongs" ("Contact");
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Ongs_Name" ON "Ongs" ("Name");
                CREATE INDEX IF NOT EXISTS "IX_Ongs_NormalizedCity" ON "Ongs" ("NormalizedCity");
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Ongs_Website" ON "Ongs" ("Website");
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Pets_Photo" ON "Pets" ("Photo");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Cities");

            migrationBuilder.DropTable(
                name: "Ongs");

            migrationBuilder.DropTable(
                name: "Pets");
        }
    }
}

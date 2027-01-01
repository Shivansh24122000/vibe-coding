using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HireFlow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCandidateDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CandidateDocuments",
                columns: table => new
                {
                    DocumentId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CandidateId = table.Column<long>(type: "bigint", nullable: false),
                    VersionNo = table.Column<int>(type: "int", nullable: false),
                    ObjectKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    OriginalName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    ByteSize = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    ScanStatus = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CandidateDocuments", x => x.DocumentId);
                    table.UniqueConstraint("AK_CandidateDocuments_CandidateId_DocumentId", x => new { x.CandidateId, x.DocumentId });
                    table.CheckConstraint("CK_CandidateDocuments_ByteSize", "[ByteSize] > 0 AND [ByteSize] <= 5242880");
                    table.CheckConstraint("CK_CandidateDocuments_ContentType", "[ContentType] = 'application/pdf'");
                    table.CheckConstraint("CK_CandidateDocuments_ObjectKey_NotBlank", "LEN(LTRIM(RTRIM([ObjectKey]))) > 0");
                    table.CheckConstraint("CK_CandidateDocuments_OriginalName_NotBlank", "LEN(LTRIM(RTRIM([OriginalName]))) > 0");
                    table.CheckConstraint("CK_CandidateDocuments_ScanStatus", "[ScanStatus] IN ('Quarantined', 'Ready', 'Rejected')");
                    table.CheckConstraint("CK_CandidateDocuments_VersionNo_Positive", "[VersionNo] > 0");
                    table.ForeignKey(
                        name: "FK_CandidateDocuments_AspNetUsers_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CandidateDocuments_AspNetUsers_UpdatedBy",
                        column: x => x.UpdatedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CandidateDocuments_CandidateProfiles_CandidateId",
                        column: x => x.CandidateId,
                        principalTable: "CandidateProfiles",
                        principalColumn: "CandidateId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CandidateDocuments_CandidateId_VersionNo",
                table: "CandidateDocuments",
                columns: new[] { "CandidateId", "VersionNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CandidateDocuments_CreatedBy",
                table: "CandidateDocuments",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_CandidateDocuments_ObjectKey",
                table: "CandidateDocuments",
                column: "ObjectKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CandidateDocuments_UpdatedBy",
                table: "CandidateDocuments",
                column: "UpdatedBy");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CandidateDocuments");
        }
    }
}

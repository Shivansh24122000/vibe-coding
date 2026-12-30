using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HireFlow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JobOpenings",
                columns: table => new
                {
                    JobId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequisitionId = table.Column<long>(type: "bigint", nullable: false),
                    JobNo = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    Slug = table.Column<string>(type: "varchar(160)", unicode: false, maxLength: 160, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    LocationId = table.Column<long>(type: "bigint", nullable: false),
                    WorkModeId = table.Column<long>(type: "bigint", nullable: false),
                    AllocatedVacancies = table.Column<int>(type: "int", nullable: false),
                    DeadlineUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobOpenings", x => x.JobId);
                    table.CheckConstraint("CK_JobOpenings_AllocatedVacancies_Positive", "[AllocatedVacancies] > 0");
                    table.CheckConstraint("CK_JobOpenings_Description_NotBlank", "LEN(LTRIM(RTRIM([Description]))) > 0");
                    table.CheckConstraint("CK_JobOpenings_JobNo_NotBlank", "LEN(LTRIM(RTRIM([JobNo]))) > 0");
                    table.CheckConstraint("CK_JobOpenings_Slug_NotBlank", "LEN(LTRIM(RTRIM([Slug]))) > 0");
                    table.CheckConstraint("CK_JobOpenings_Status", "[Status] IN ('Draft', 'Published', 'OnHold', 'Closed', 'Cancelled')");
                    table.CheckConstraint("CK_JobOpenings_Title_NotBlank", "LEN(LTRIM(RTRIM([Title]))) > 0");
                    table.ForeignKey(
                        name: "FK_JobOpenings_AspNetUsers_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobOpenings_AspNetUsers_UpdatedBy",
                        column: x => x.UpdatedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobOpenings_HiringRequisitions_RequisitionId",
                        column: x => x.RequisitionId,
                        principalTable: "HiringRequisitions",
                        principalColumn: "RequisitionId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobOpenings_Locations_LocationId",
                        column: x => x.LocationId,
                        principalTable: "Locations",
                        principalColumn: "LocationId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobOpenings_WorkModes_WorkModeId",
                        column: x => x.WorkModeId,
                        principalTable: "WorkModes",
                        principalColumn: "WorkModeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "JobRecruiters",
                columns: table => new
                {
                    JobId = table.Column<long>(type: "bigint", nullable: false),
                    EmployeeId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobRecruiters", x => new { x.JobId, x.EmployeeId });
                    table.ForeignKey(
                        name: "FK_JobRecruiters_EmployeeProfiles_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "EmployeeProfiles",
                        principalColumn: "EmployeeId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobRecruiters_JobOpenings_JobId",
                        column: x => x.JobId,
                        principalTable: "JobOpenings",
                        principalColumn: "JobId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JobSkills",
                columns: table => new
                {
                    JobId = table.Column<long>(type: "bigint", nullable: false),
                    SkillId = table.Column<long>(type: "bigint", nullable: false),
                    Required = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobSkills", x => new { x.JobId, x.SkillId });
                    table.ForeignKey(
                        name: "FK_JobSkills_JobOpenings_JobId",
                        column: x => x.JobId,
                        principalTable: "JobOpenings",
                        principalColumn: "JobId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_JobSkills_Skills_SkillId",
                        column: x => x.SkillId,
                        principalTable: "Skills",
                        principalColumn: "SkillId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobOpenings_CreatedBy",
                table: "JobOpenings",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_JobOpenings_JobNo",
                table: "JobOpenings",
                column: "JobNo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobOpenings_LocationId",
                table: "JobOpenings",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_JobOpenings_PublicListing",
                table: "JobOpenings",
                columns: new[] { "Status", "DeadlineUtc", "PublishedAtUtc", "JobId" });

            migrationBuilder.CreateIndex(
                name: "IX_JobOpenings_Requisition_Status",
                table: "JobOpenings",
                columns: new[] { "RequisitionId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_JobOpenings_RequisitionId",
                table: "JobOpenings",
                column: "RequisitionId");

            migrationBuilder.CreateIndex(
                name: "IX_JobOpenings_Slug",
                table: "JobOpenings",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobOpenings_UpdatedBy",
                table: "JobOpenings",
                column: "UpdatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_JobOpenings_WorkModeId",
                table: "JobOpenings",
                column: "WorkModeId");

            migrationBuilder.CreateIndex(
                name: "IX_JobRecruiters_EmployeeId",
                table: "JobRecruiters",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_JobSkills_SkillId",
                table: "JobSkills",
                column: "SkillId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobRecruiters");

            migrationBuilder.DropTable(
                name: "JobSkills");

            migrationBuilder.DropTable(
                name: "JobOpenings");
        }
    }
}

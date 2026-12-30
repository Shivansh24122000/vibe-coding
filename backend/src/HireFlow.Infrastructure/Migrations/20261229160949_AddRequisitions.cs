using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HireFlow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRequisitions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HiringRequisitions",
                columns: table => new
                {
                    RequisitionId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequestNo = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    DepartmentId = table.Column<long>(type: "bigint", nullable: false),
                    DesignationId = table.Column<long>(type: "bigint", nullable: false),
                    EmploymentTypeId = table.Column<long>(type: "bigint", nullable: false),
                    RequestedByEmployeeId = table.Column<long>(type: "bigint", nullable: false),
                    VacancyCount = table.Column<int>(type: "int", nullable: false),
                    MinExperienceMonths = table.Column<int>(type: "int", nullable: false),
                    MaxExperienceMonths = table.Column<int>(type: "int", nullable: false),
                    SalaryMin = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    SalaryMax = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false),
                    Priority = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ExpectedJoiningDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    RequestVersion = table.Column<int>(type: "int", nullable: false),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HiringRequisitions", x => x.RequisitionId);
                    table.CheckConstraint("CK_HiringRequisitions_Currency_Format", "LEN([Currency]) = 3 AND [Currency] = UPPER([Currency]) AND [Currency] NOT LIKE '%[^A-Z]%'");
                    table.CheckConstraint("CK_HiringRequisitions_Experience_Range", "[MinExperienceMonths] >= 0 AND [MaxExperienceMonths] >= [MinExperienceMonths]");
                    table.CheckConstraint("CK_HiringRequisitions_Priority", "[Priority] IN ('Low', 'Medium', 'High', 'Urgent')");
                    table.CheckConstraint("CK_HiringRequisitions_Reason_NotBlank", "LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.CheckConstraint("CK_HiringRequisitions_RequestNo_NotBlank", "LEN(LTRIM(RTRIM([RequestNo]))) > 0");
                    table.CheckConstraint("CK_HiringRequisitions_RequestVersion_Positive", "[RequestVersion] > 0");
                    table.CheckConstraint("CK_HiringRequisitions_Salary_Range", "[SalaryMin] >= 0 AND [SalaryMax] > 0 AND [SalaryMax] >= [SalaryMin]");
                    table.CheckConstraint("CK_HiringRequisitions_Status", "[Status] IN ('Draft', 'Submitted', 'Returned', 'Approved', 'Rejected', 'Cancelled')");
                    table.CheckConstraint("CK_HiringRequisitions_VacancyCount_Positive", "[VacancyCount] > 0");
                    table.ForeignKey(
                        name: "FK_HiringRequisitions_AspNetUsers_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HiringRequisitions_AspNetUsers_UpdatedBy",
                        column: x => x.UpdatedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HiringRequisitions_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "DepartmentId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HiringRequisitions_Designations_DesignationId",
                        column: x => x.DesignationId,
                        principalTable: "Designations",
                        principalColumn: "DesignationId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HiringRequisitions_EmployeeProfiles_RequestedByEmployeeId",
                        column: x => x.RequestedByEmployeeId,
                        principalTable: "EmployeeProfiles",
                        principalColumn: "EmployeeId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HiringRequisitions_EmploymentTypes_EmploymentTypeId",
                        column: x => x.EmploymentTypeId,
                        principalTable: "EmploymentTypes",
                        principalColumn: "EmploymentTypeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RequisitionApprovals",
                columns: table => new
                {
                    ApprovalId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequisitionId = table.Column<long>(type: "bigint", nullable: false),
                    RequestVersion = table.Column<int>(type: "int", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Decision = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ActedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequisitionApprovals", x => x.ApprovalId);
                    table.CheckConstraint("CK_RequisitionApprovals_Decision", "[Decision] IN ('Submitted', 'Approved', 'Returned', 'Rejected', 'Cancelled')");
                    table.CheckConstraint("CK_RequisitionApprovals_ReasonRequired", "([Decision] NOT IN ('Returned', 'Rejected', 'Cancelled')) OR ([Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0)");
                    table.CheckConstraint("CK_RequisitionApprovals_RequestVersion_Positive", "[RequestVersion] > 0");
                    table.ForeignKey(
                        name: "FK_RequisitionApprovals_AspNetUsers_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequisitionApprovals_HiringRequisitions_RequisitionId",
                        column: x => x.RequisitionId,
                        principalTable: "HiringRequisitions",
                        principalColumn: "RequisitionId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RequisitionSkills",
                columns: table => new
                {
                    RequisitionId = table.Column<long>(type: "bigint", nullable: false),
                    SkillId = table.Column<long>(type: "bigint", nullable: false),
                    Required = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequisitionSkills", x => new { x.RequisitionId, x.SkillId });
                    table.ForeignKey(
                        name: "FK_RequisitionSkills_HiringRequisitions_RequisitionId",
                        column: x => x.RequisitionId,
                        principalTable: "HiringRequisitions",
                        principalColumn: "RequisitionId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RequisitionSkills_Skills_SkillId",
                        column: x => x.SkillId,
                        principalTable: "Skills",
                        principalColumn: "SkillId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequisitions_CreatedBy",
                table: "HiringRequisitions",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequisitions_DepartmentId",
                table: "HiringRequisitions",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequisitions_DesignationId",
                table: "HiringRequisitions",
                column: "DesignationId");

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequisitions_EmploymentTypeId",
                table: "HiringRequisitions",
                column: "EmploymentTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequisitions_RequestedByEmployeeId",
                table: "HiringRequisitions",
                column: "RequestedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequisitions_RequestNo",
                table: "HiringRequisitions",
                column: "RequestNo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequisitions_Status_CreatedAtUtc",
                table: "HiringRequisitions",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequisitions_UpdatedBy",
                table: "HiringRequisitions",
                column: "UpdatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_RequisitionApprovals_ActorUserId",
                table: "RequisitionApprovals",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RequisitionApprovals_RequisitionId",
                table: "RequisitionApprovals",
                column: "RequisitionId");

            migrationBuilder.CreateIndex(
                name: "IX_RequisitionApprovals_RequisitionId_ActedAtUtc",
                table: "RequisitionApprovals",
                columns: new[] { "RequisitionId", "ActedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_RequisitionSkills_SkillId",
                table: "RequisitionSkills",
                column: "SkillId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RequisitionApprovals");

            migrationBuilder.DropTable(
                name: "RequisitionSkills");

            migrationBuilder.DropTable(
                name: "HiringRequisitions");
        }
    }
}

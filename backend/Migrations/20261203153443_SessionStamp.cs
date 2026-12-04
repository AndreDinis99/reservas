using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reservas.Api.Migrations
{
    /// <inheritdoc />
    public partial class SessionStamp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SessionStamp",
                table: "Users",
                type: "TEXT",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            // Contas já existentes: cada uma recebe um carimbo aleatório próprio (randomblob é calculado por linha,
            // 128 bits em hexadecimal, o mesmo formato de User.NewSessionStamp). Nenhuma fica vazia nem igual às
            // outras, e os cookies antigos (que não têm carimbo) deixam de valer: basta voltar a entrar.
            migrationBuilder.Sql("UPDATE \"Users\" SET \"SessionStamp\" = lower(hex(randomblob(16)));");

            // O contador antigo deixa de ser usado.
            migrationBuilder.DropColumn(
                name: "SessionVersion",
                table: "Users");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SessionStamp",
                table: "Users");

            migrationBuilder.AddColumn<int>(
                name: "SessionVersion",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }
    }
}

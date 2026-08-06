using SQLite;

namespace Nox.Models;

public class Conversation
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }
    public string Title { get; set; } = "Nouvelle discussion";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

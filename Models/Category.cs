using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Models;

public class Category
{
    public int CategoryId { get; set; }

    [Required, StringLength(100), Display(Name = "Category")]
    public string CategoryName { get; set; } = "";

    [StringLength(500)]
    public string? Description { get; set; }

    [StringLength(50), Display(Name = "Icon (Bootstrap Icons name)")]
    public string? Icon { get; set; }

    public ICollection<Product> Products { get; set; } = new List<Product>();
}

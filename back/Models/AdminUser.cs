using System.ComponentModel.DataAnnotations.Schema;

namespace ERental.Models;

public class AdminUser : SystemUser
{
    [NotMapped]
    public override string UserType => "admin";
}

using System.ComponentModel.DataAnnotations.Schema;

namespace ERental.Models;

public class FinanceUser : SystemUser
{
    [NotMapped]
    public override string UserType => "finance";
}

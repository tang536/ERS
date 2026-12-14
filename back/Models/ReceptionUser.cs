using System.ComponentModel.DataAnnotations.Schema;

namespace ERental.Models;

public class ReceptionUser : SystemUser
{
    [NotMapped]
    public override string UserType => "reception";
}

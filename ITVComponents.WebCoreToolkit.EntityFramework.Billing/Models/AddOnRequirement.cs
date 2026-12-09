using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace ITVComponents.WebCoreToolkit.EntityFramework.Billing.Models
{
    /// <summary>
    /// A feature an <see cref="AddOn"/> requires to be useful, referenced by string <see cref="RequiredFeatureKey"/>.
    /// The requirement is met when the feature is granted by the chosen plan or by ANOTHER add-on booked in the same
    /// subscription — never by the add-on itself. Checked when a new subscription is checked out; changes made in the
    /// provider's portal can't be blocked and are only reported after mirroring.
    /// </summary>
    [Index(nameof(AddOnId), nameof(RequiredFeatureKey), IsUnique = true, Name = "IX_UniqueAddOnRequirement")]
    public class AddOnRequirement
    {
        [Key]
        public int AddOnRequirementId { get; set; }

        public int AddOnId { get; set; }

        [Required, MaxLength(256)]
        public string RequiredFeatureKey { get; set; } = string.Empty;

        [ForeignKey(nameof(AddOnId))]
        public virtual AddOn? AddOn { get; set; }
    }
}

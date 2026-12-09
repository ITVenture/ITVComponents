using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace ITVComponents.WebCoreToolkit.EntityFramework.Billing.Models
{
    /// <summary>An add-on whose required feature is granted neither by the plan nor by another chosen add-on.</summary>
    public sealed record UnmetAddOnRequirement(int AddOnId, string AddOnName, string RequiredFeatureKey);

    /// <summary>The features one add-on grants and requires, as input to <see cref="AddOnRequirementRules.FindUnmet"/>.</summary>
    public sealed record AddOnFeatureSet(int AddOnId, string Name, IReadOnlyCollection<string> FeatureKeys, IReadOnlyCollection<string> RequiredFeatureKeys);

    /// <summary>
    /// Thrown when a checkout would combine add-ons whose requirements aren't met. Derives from
    /// <see cref="InvalidOperationException"/> like the other checkout refusals.
    /// </summary>
    public class AddOnRequirementException : InvalidOperationException
    {
        public AddOnRequirementException(IReadOnlyList<UnmetAddOnRequirement> unmet)
            : base(AddOnRequirementRules.Describe(unmet))
        {
            Unmet = unmet;
        }

        public IReadOnlyList<UnmetAddOnRequirement> Unmet { get; }
    }

    /// <summary>
    /// Rules for <see cref="AddOnRequirement"/>: an add-on's required feature must be granted by the plan or by
    /// ANOTHER add-on of the same selection — never by the add-on itself. Feature keys compare case-insensitively.
    /// </summary>
    public static class AddOnRequirementRules
    {
        /// <summary>Returns every requirement of <paramref name="addOns"/> that the selection leaves unmet.</summary>
        public static IReadOnlyList<UnmetAddOnRequirement> FindUnmet(IEnumerable<string> planFeatureKeys, IReadOnlyCollection<AddOnFeatureSet> addOns)
        {
            var planFeatures = new HashSet<string>(planFeatureKeys, StringComparer.OrdinalIgnoreCase);
            var result = new List<UnmetAddOnRequirement>();
            foreach (var addOn in addOns)
            {
                foreach (var required in addOn.RequiredFeatureKeys.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (planFeatures.Contains(required))
                    {
                        continue;
                    }

                    var grantedByOther = addOns.Any(o => o.AddOnId != addOn.AddOnId
                                                         && o.FeatureKeys.Contains(required, StringComparer.OrdinalIgnoreCase));
                    if (!grantedByOther)
                    {
                        result.Add(new UnmetAddOnRequirement(addOn.AddOnId, addOn.Name, required));
                    }
                }
            }

            return result;
        }

        /// <summary>Loads the plan's and the add-ons' features and returns the unmet requirements of the selection.</summary>
        public static Task<IReadOnlyList<UnmetAddOnRequirement>> FindUnmetAsync(IBillingContext db, int planId, IReadOnlyCollection<int> addOnIds, CancellationToken cancellationToken = default)
            => FindUnmetAsync(db, new[] { planId }, addOnIds, cancellationToken);

        /// <summary>
        /// Same for an existing subscription, whose items may carry more than one plan line: the features of all
        /// <paramref name="planIds"/> count.
        /// </summary>
        public static async Task<IReadOnlyList<UnmetAddOnRequirement>> FindUnmetAsync(IBillingContext db, IReadOnlyCollection<int> planIds, IReadOnlyCollection<int> addOnIds, CancellationToken cancellationToken = default)
        {
            if (addOnIds.Count == 0)
            {
                return Array.Empty<UnmetAddOnRequirement>();
            }

            var planFeatures = await db.PlanFeatures.AsNoTracking()
                .Where(f => planIds.Contains(f.PlanId))
                .Select(f => f.FeatureKey)
                .ToListAsync(cancellationToken);

            return FindUnmet(planFeatures, await LoadFeatureSetsAsync(db, addOnIds, cancellationToken));
        }

        /// <summary>Loads the granted and required feature keys of the given add-ons.</summary>
        public static async Task<IReadOnlyList<AddOnFeatureSet>> LoadFeatureSetsAsync(IBillingContext db, IReadOnlyCollection<int> addOnIds, CancellationToken cancellationToken = default)
        {
            var addOns = await db.AddOns.AsNoTracking()
                .Where(a => addOnIds.Contains(a.AddOnId))
                .Select(a => new
                {
                    a.AddOnId,
                    a.Name,
                    Features = a.Features.Select(f => f.FeatureKey).ToList(),
                    Requires = a.Requirements.Select(r => r.RequiredFeatureKey).ToList()
                })
                .ToListAsync(cancellationToken);

            return addOns.Select(a => new AddOnFeatureSet(a.AddOnId, a.Name, a.Features, a.Requires)).ToList();
        }

        /// <summary>
        /// Throws <see cref="AddOnRequirementException"/> when the selection leaves a requirement unmet. Call from a
        /// checkout factory before anything is created at the provider.
        /// </summary>
        public static async Task EnsureRequirementsMetAsync(IBillingContext db, int planId, IReadOnlyCollection<int> addOnIds, CancellationToken cancellationToken = default)
        {
            var unmet = await FindUnmetAsync(db, planId, addOnIds, cancellationToken);
            if (unmet.Count != 0)
            {
                throw new AddOnRequirementException(unmet);
            }
        }

        /// <summary>One line per unmet requirement, for logs and exception messages.</summary>
        public static string Describe(IEnumerable<UnmetAddOnRequirement> unmet)
            => string.Join(" ", unmet.Select(u =>
                $"Add-on {u.AddOnId} ('{u.AddOnName}') requires feature '{u.RequiredFeatureKey}', which neither the plan nor another chosen add-on grants."));
    }
}

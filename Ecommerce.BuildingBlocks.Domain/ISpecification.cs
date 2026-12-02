namespace ECommerce.BuildingBlocks.Domain
{
    public interface ISpecification<in T>
    {
        bool IsSatisfiedBy(T candidate);
    }
}

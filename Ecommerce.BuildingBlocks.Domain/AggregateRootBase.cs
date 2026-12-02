namespace ECommerce.BuildingBlocks.Domain
{
    public abstract class AggregateRootBase<TId> : EntityBase<TId>, IAggregateRoot
    {
        protected AggregateRootBase(TId id) : base(id)
        {
        }
    }
}

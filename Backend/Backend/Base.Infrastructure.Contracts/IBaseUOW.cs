namespace Base.Infrastructure.Contracts;

public interface IBaseUOW
{
    Task<int> SaveChangesAsync();

}
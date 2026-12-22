using System;
using System.Threading.Tasks;
using Selvage;

namespace Objects.Functions;

// 14 · Async method that repeats an operation.
public static class Retry
{
    public static async Task<T> RunAsync<T>(Func<Task<T>> action, int maximum)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action();
            }
            catch (Exception e) when (Again(e is TimeoutException, attempt, maximum))
            {
                await Task.Yield();
            }
        }
    }

    [Verify]
    public static bool Again(bool transient, int attempt, int maximum)
    {
        Spec.Ensures((bool r) => !r || (transient && attempt < maximum));
        Spec.Ensures((bool r) => r || !transient || attempt >= maximum);

#if REFUTED
        // Broken variant: one attempt too many.
        return transient && attempt <= maximum;
#else
        return transient && attempt < maximum;
#endif
    }
}

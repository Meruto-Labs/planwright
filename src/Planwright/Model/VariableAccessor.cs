using System.Linq.Expressions;
using System.Reflection;

namespace Planwright;

/// <summary>Compiled getter and setter for the planning variable.</summary>
internal sealed class VariableAccessor<TEntity, TValue>
{
    private readonly Func<TEntity, TValue> _get;
    private readonly Action<TEntity, TValue> _set;

    private VariableAccessor(Func<TEntity, TValue> get, Action<TEntity, TValue> set)
    {
        _get = get;
        _set = set;
    }

    public static VariableAccessor<TEntity, TValue> From(Expression<Func<TEntity, TValue>> variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        if (variable.Body is not MemberExpression member || member.Expression != variable.Parameters[0])
        {
            throw new ArgumentException(
                "The planning variable must be a direct property or field access such as 's => s.Employee'.",
                nameof(variable));
        }

        bool writable = member.Member switch
        {
            PropertyInfo p => p.CanWrite && p.SetMethod is { IsStatic: false } set && !IsInitOnly(set),
            FieldInfo f => !f.IsInitOnly && !f.IsLiteral && !f.IsStatic,
            _ => false,
        };
        if (!writable)
        {
            throw new ArgumentException(
                $"The planning variable '{member.Member.Name}' must be a writable instance property or field.",
                nameof(variable));
        }

        var entity = Expression.Parameter(typeof(TEntity), "entity");
        var value = Expression.Parameter(typeof(TValue), "value");
        var target = Expression.MakeMemberAccess(entity, member.Member);
        var getter = Expression.Lambda<Func<TEntity, TValue>>(target, entity).Compile();
        var setter = Expression.Lambda<Action<TEntity, TValue>>(Expression.Assign(target, value), entity, value).Compile();
        return new VariableAccessor<TEntity, TValue>(getter, setter);
    }

    public TValue Get(TEntity entity) => _get(entity);

    public void Set(TEntity entity, TValue value) => _set(entity, value);

    private static bool IsInitOnly(MethodInfo setter) =>
        setter.ReturnParameter.GetRequiredCustomModifiers()
            .Any(m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit");
}

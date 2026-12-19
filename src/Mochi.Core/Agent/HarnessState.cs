using Microsoft.Agents.AI;

namespace Mochi.Core.Agent;

public sealed record HarnessState(string Mode, IReadOnlyList<TodoItem> Todos);

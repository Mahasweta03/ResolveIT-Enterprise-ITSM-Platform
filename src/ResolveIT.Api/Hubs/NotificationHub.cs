using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ResolveIT.Api.Hubs;

[Authorize]
public class NotificationHub : Hub { }

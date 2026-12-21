namespace Aix.Service.Messaging;

// callback function for async message call
// usage:
// ref.Call(req, async reply =>{
//     var resp = await reply;
//     ...
// });
public delegate Task Callback<T>(Task<T> reply) where T : Response;

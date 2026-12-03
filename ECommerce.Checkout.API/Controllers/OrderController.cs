using Ecommerce.SharedKernel.Errors;
using ECommerce.Checkout.API.Application;
using ECommerce.Checkout.API.Controllers.Mappers;
using ECommerce.Checkout.API.DTOs;
using Microsoft.AspNetCore.Mvc;

namespace ECommerce.Checkout.API.Controllers
{
    [Route("api/checkout/orders")]
    [ApiController]
    public class OrderController(CreateOrderUseCase createOrderUseCase) : ControllerBase
    {
        [HttpPost]
        public async Task<IActionResult> Post(
            CreateOrderRequest request,
            [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
                return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bad Request",
                    detail: "O header Idempotency-Key e obrigatorio.");

            idempotencyKey = idempotencyKey.Trim();
            HttpContext.SetCorrelationId(idempotencyKey);

            var result = await createOrderUseCase.ExecuteAsync(request.ToCommand(idempotencyKey), cancellationToken);

            return Accepted(result.ToResponse());
        }
    }
}

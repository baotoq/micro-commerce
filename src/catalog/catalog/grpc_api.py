"""What Cart and Checkout call, as proto/catalog/v1/catalog.proto describes it."""

import hmac
from uuid import UUID

import grpc
from grpc.aio import ServicerContext

from catalog import storefront
from catalog.database import Sessions
from catalog.domain import ProductId
from catalog.v1 import catalog_pb2 as pb
from catalog.v1 import catalog_pb2_grpc

MAX_PRODUCTS = 50


class CatalogService(catalog_pb2_grpc.CatalogServiceServicer):
    def __init__(self, sessions: Sessions, token: str) -> None:
        self._sessions = sessions
        self._authorization = f"Bearer {token}".encode()

    async def GetProducts(  # noqa: N802
        self, request: pb.GetProductsRequest, context: ServicerContext[pb.GetProductsRequest, pb.GetProductsResponse]
    ) -> pb.GetProductsResponse:
        sent = dict(context.invocation_metadata() or ()).get("authorization", "")
        if not hmac.compare_digest(sent.encode() if isinstance(sent, str) else sent, self._authorization):
            await context.abort(grpc.StatusCode.UNAUTHENTICATED, "The token is missing or wrong.")
        if len(request.product_ids) > MAX_PRODUCTS:
            await context.abort(grpc.StatusCode.INVALID_ARGUMENT, f"At most {MAX_PRODUCTS} Products at once.")
        try:
            product_ids = [ProductId(UUID(i)) for i in request.product_ids]
        except ValueError:
            await context.abort(grpc.StatusCode.INVALID_ARGUMENT, "A Product ID isn't a UUID.")

        async with self._sessions() as session:
            cards = await storefront.find_many_published(session, product_ids)
        return pb.GetProductsResponse(
            products=[
                pb.Product(
                    id=str(card.id),
                    name=card.name,
                    price=card.price,
                    cover_image_id=None if card.cover_image_id is None else str(card.cover_image_id),
                )
                for card in cards
            ]
        )


def serve(host: str, port: int, service: CatalogService) -> grpc.aio.Server:
    server = grpc.aio.server()
    catalog_pb2_grpc.add_CatalogServiceServicer_to_server(service, server)  # type: ignore[no-untyped-call]
    server.add_insecure_port(f"{host}:{port}")
    return server

import type * as grpc from '@grpc/grpc-js';
import type { MessageTypeDefinition } from '@grpc/proto-loader';

import type { Timestamp as _google_protobuf_Timestamp, Timestamp__Output as _google_protobuf_Timestamp__Output } from './google/protobuf/Timestamp.ts';
import type { ClosePaymentRequest as _microcommerce_payment_v1_ClosePaymentRequest, ClosePaymentRequest__Output as _microcommerce_payment_v1_ClosePaymentRequest__Output } from './microcommerce/payment/v1/ClosePaymentRequest.ts';
import type { ClosePaymentResponse as _microcommerce_payment_v1_ClosePaymentResponse, ClosePaymentResponse__Output as _microcommerce_payment_v1_ClosePaymentResponse__Output } from './microcommerce/payment/v1/ClosePaymentResponse.ts';
import type { OpenPaymentRequest as _microcommerce_payment_v1_OpenPaymentRequest, OpenPaymentRequest__Output as _microcommerce_payment_v1_OpenPaymentRequest__Output } from './microcommerce/payment/v1/OpenPaymentRequest.ts';
import type { OpenPaymentResponse as _microcommerce_payment_v1_OpenPaymentResponse, OpenPaymentResponse__Output as _microcommerce_payment_v1_OpenPaymentResponse__Output } from './microcommerce/payment/v1/OpenPaymentResponse.ts';
import type { PaymentServiceClient as _microcommerce_payment_v1_PaymentServiceClient, PaymentServiceDefinition as _microcommerce_payment_v1_PaymentServiceDefinition } from './microcommerce/payment/v1/PaymentService.ts';
import type { RefundPaymentRequest as _microcommerce_payment_v1_RefundPaymentRequest, RefundPaymentRequest__Output as _microcommerce_payment_v1_RefundPaymentRequest__Output } from './microcommerce/payment/v1/RefundPaymentRequest.ts';
import type { RefundPaymentResponse as _microcommerce_payment_v1_RefundPaymentResponse, RefundPaymentResponse__Output as _microcommerce_payment_v1_RefundPaymentResponse__Output } from './microcommerce/payment/v1/RefundPaymentResponse.ts';

type SubtypeConstructor<Constructor extends new (...args: any) => any, Subtype> = {
  new(...args: ConstructorParameters<Constructor>): Subtype;
};

export interface ProtoGrpcType {
  google: {
    protobuf: {
      Timestamp: MessageTypeDefinition<_google_protobuf_Timestamp, _google_protobuf_Timestamp__Output>
    }
  }
  microcommerce: {
    payment: {
      v1: {
        ClosePaymentRequest: MessageTypeDefinition<_microcommerce_payment_v1_ClosePaymentRequest, _microcommerce_payment_v1_ClosePaymentRequest__Output>
        ClosePaymentResponse: MessageTypeDefinition<_microcommerce_payment_v1_ClosePaymentResponse, _microcommerce_payment_v1_ClosePaymentResponse__Output>
        OpenPaymentRequest: MessageTypeDefinition<_microcommerce_payment_v1_OpenPaymentRequest, _microcommerce_payment_v1_OpenPaymentRequest__Output>
        OpenPaymentResponse: MessageTypeDefinition<_microcommerce_payment_v1_OpenPaymentResponse, _microcommerce_payment_v1_OpenPaymentResponse__Output>
        PaymentService: SubtypeConstructor<typeof grpc.Client, _microcommerce_payment_v1_PaymentServiceClient> & { service: _microcommerce_payment_v1_PaymentServiceDefinition }
        RefundPaymentRequest: MessageTypeDefinition<_microcommerce_payment_v1_RefundPaymentRequest, _microcommerce_payment_v1_RefundPaymentRequest__Output>
        RefundPaymentResponse: MessageTypeDefinition<_microcommerce_payment_v1_RefundPaymentResponse, _microcommerce_payment_v1_RefundPaymentResponse__Output>
      }
    }
  }
}


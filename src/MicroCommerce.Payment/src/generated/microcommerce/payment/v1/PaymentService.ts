// Original file: proto/payment/v1/payment.proto

import type * as grpc from '@grpc/grpc-js'
import type { MethodDefinition } from '@grpc/proto-loader'
import type { ClosePaymentRequest as _microcommerce_payment_v1_ClosePaymentRequest, ClosePaymentRequest__Output as _microcommerce_payment_v1_ClosePaymentRequest__Output } from '../../../microcommerce/payment/v1/ClosePaymentRequest.ts';
import type { ClosePaymentResponse as _microcommerce_payment_v1_ClosePaymentResponse, ClosePaymentResponse__Output as _microcommerce_payment_v1_ClosePaymentResponse__Output } from '../../../microcommerce/payment/v1/ClosePaymentResponse.ts';
import type { OpenPaymentRequest as _microcommerce_payment_v1_OpenPaymentRequest, OpenPaymentRequest__Output as _microcommerce_payment_v1_OpenPaymentRequest__Output } from '../../../microcommerce/payment/v1/OpenPaymentRequest.ts';
import type { OpenPaymentResponse as _microcommerce_payment_v1_OpenPaymentResponse, OpenPaymentResponse__Output as _microcommerce_payment_v1_OpenPaymentResponse__Output } from '../../../microcommerce/payment/v1/OpenPaymentResponse.ts';
import type { RefundPaymentRequest as _microcommerce_payment_v1_RefundPaymentRequest, RefundPaymentRequest__Output as _microcommerce_payment_v1_RefundPaymentRequest__Output } from '../../../microcommerce/payment/v1/RefundPaymentRequest.ts';
import type { RefundPaymentResponse as _microcommerce_payment_v1_RefundPaymentResponse, RefundPaymentResponse__Output as _microcommerce_payment_v1_RefundPaymentResponse__Output } from '../../../microcommerce/payment/v1/RefundPaymentResponse.ts';

export interface PaymentServiceClient extends grpc.Client {
  ClosePayment(argument: _microcommerce_payment_v1_ClosePaymentRequest, metadata: grpc.Metadata, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_ClosePaymentResponse__Output>): grpc.ClientUnaryCall;
  ClosePayment(argument: _microcommerce_payment_v1_ClosePaymentRequest, metadata: grpc.Metadata, callback: grpc.requestCallback<_microcommerce_payment_v1_ClosePaymentResponse__Output>): grpc.ClientUnaryCall;
  ClosePayment(argument: _microcommerce_payment_v1_ClosePaymentRequest, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_ClosePaymentResponse__Output>): grpc.ClientUnaryCall;
  ClosePayment(argument: _microcommerce_payment_v1_ClosePaymentRequest, callback: grpc.requestCallback<_microcommerce_payment_v1_ClosePaymentResponse__Output>): grpc.ClientUnaryCall;
  closePayment(argument: _microcommerce_payment_v1_ClosePaymentRequest, metadata: grpc.Metadata, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_ClosePaymentResponse__Output>): grpc.ClientUnaryCall;
  closePayment(argument: _microcommerce_payment_v1_ClosePaymentRequest, metadata: grpc.Metadata, callback: grpc.requestCallback<_microcommerce_payment_v1_ClosePaymentResponse__Output>): grpc.ClientUnaryCall;
  closePayment(argument: _microcommerce_payment_v1_ClosePaymentRequest, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_ClosePaymentResponse__Output>): grpc.ClientUnaryCall;
  closePayment(argument: _microcommerce_payment_v1_ClosePaymentRequest, callback: grpc.requestCallback<_microcommerce_payment_v1_ClosePaymentResponse__Output>): grpc.ClientUnaryCall;
  
  OpenPayment(argument: _microcommerce_payment_v1_OpenPaymentRequest, metadata: grpc.Metadata, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_OpenPaymentResponse__Output>): grpc.ClientUnaryCall;
  OpenPayment(argument: _microcommerce_payment_v1_OpenPaymentRequest, metadata: grpc.Metadata, callback: grpc.requestCallback<_microcommerce_payment_v1_OpenPaymentResponse__Output>): grpc.ClientUnaryCall;
  OpenPayment(argument: _microcommerce_payment_v1_OpenPaymentRequest, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_OpenPaymentResponse__Output>): grpc.ClientUnaryCall;
  OpenPayment(argument: _microcommerce_payment_v1_OpenPaymentRequest, callback: grpc.requestCallback<_microcommerce_payment_v1_OpenPaymentResponse__Output>): grpc.ClientUnaryCall;
  openPayment(argument: _microcommerce_payment_v1_OpenPaymentRequest, metadata: grpc.Metadata, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_OpenPaymentResponse__Output>): grpc.ClientUnaryCall;
  openPayment(argument: _microcommerce_payment_v1_OpenPaymentRequest, metadata: grpc.Metadata, callback: grpc.requestCallback<_microcommerce_payment_v1_OpenPaymentResponse__Output>): grpc.ClientUnaryCall;
  openPayment(argument: _microcommerce_payment_v1_OpenPaymentRequest, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_OpenPaymentResponse__Output>): grpc.ClientUnaryCall;
  openPayment(argument: _microcommerce_payment_v1_OpenPaymentRequest, callback: grpc.requestCallback<_microcommerce_payment_v1_OpenPaymentResponse__Output>): grpc.ClientUnaryCall;
  
  RefundPayment(argument: _microcommerce_payment_v1_RefundPaymentRequest, metadata: grpc.Metadata, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_RefundPaymentResponse__Output>): grpc.ClientUnaryCall;
  RefundPayment(argument: _microcommerce_payment_v1_RefundPaymentRequest, metadata: grpc.Metadata, callback: grpc.requestCallback<_microcommerce_payment_v1_RefundPaymentResponse__Output>): grpc.ClientUnaryCall;
  RefundPayment(argument: _microcommerce_payment_v1_RefundPaymentRequest, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_RefundPaymentResponse__Output>): grpc.ClientUnaryCall;
  RefundPayment(argument: _microcommerce_payment_v1_RefundPaymentRequest, callback: grpc.requestCallback<_microcommerce_payment_v1_RefundPaymentResponse__Output>): grpc.ClientUnaryCall;
  refundPayment(argument: _microcommerce_payment_v1_RefundPaymentRequest, metadata: grpc.Metadata, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_RefundPaymentResponse__Output>): grpc.ClientUnaryCall;
  refundPayment(argument: _microcommerce_payment_v1_RefundPaymentRequest, metadata: grpc.Metadata, callback: grpc.requestCallback<_microcommerce_payment_v1_RefundPaymentResponse__Output>): grpc.ClientUnaryCall;
  refundPayment(argument: _microcommerce_payment_v1_RefundPaymentRequest, options: grpc.CallOptions, callback: grpc.requestCallback<_microcommerce_payment_v1_RefundPaymentResponse__Output>): grpc.ClientUnaryCall;
  refundPayment(argument: _microcommerce_payment_v1_RefundPaymentRequest, callback: grpc.requestCallback<_microcommerce_payment_v1_RefundPaymentResponse__Output>): grpc.ClientUnaryCall;
  
}

export interface PaymentServiceHandlers extends grpc.UntypedServiceImplementation {
  ClosePayment: grpc.handleUnaryCall<_microcommerce_payment_v1_ClosePaymentRequest__Output, _microcommerce_payment_v1_ClosePaymentResponse>;
  
  OpenPayment: grpc.handleUnaryCall<_microcommerce_payment_v1_OpenPaymentRequest__Output, _microcommerce_payment_v1_OpenPaymentResponse>;
  
  RefundPayment: grpc.handleUnaryCall<_microcommerce_payment_v1_RefundPaymentRequest__Output, _microcommerce_payment_v1_RefundPaymentResponse>;
  
}

export interface PaymentServiceDefinition extends grpc.ServiceDefinition {
  ClosePayment: MethodDefinition<_microcommerce_payment_v1_ClosePaymentRequest, _microcommerce_payment_v1_ClosePaymentResponse, _microcommerce_payment_v1_ClosePaymentRequest__Output, _microcommerce_payment_v1_ClosePaymentResponse__Output>
  OpenPayment: MethodDefinition<_microcommerce_payment_v1_OpenPaymentRequest, _microcommerce_payment_v1_OpenPaymentResponse, _microcommerce_payment_v1_OpenPaymentRequest__Output, _microcommerce_payment_v1_OpenPaymentResponse__Output>
  RefundPayment: MethodDefinition<_microcommerce_payment_v1_RefundPaymentRequest, _microcommerce_payment_v1_RefundPaymentResponse, _microcommerce_payment_v1_RefundPaymentRequest__Output, _microcommerce_payment_v1_RefundPaymentResponse__Output>
}

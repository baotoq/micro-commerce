// Original file: proto/payment/v1/payment.proto

import type { Timestamp as _google_protobuf_Timestamp, Timestamp__Output as _google_protobuf_Timestamp__Output } from '../../../google/protobuf/Timestamp.ts';
import type { Long } from '@grpc/proto-loader';

export interface OpenPaymentRequest {
  'orderId'?: (string);
  'accountId'?: (string);
  'amount'?: (number | string | Long);
  'deadline'?: (_google_protobuf_Timestamp | null);
}

export interface OpenPaymentRequest__Output {
  'orderId': (string);
  'accountId': (string);
  'amount': (number);
  'deadline': (_google_protobuf_Timestamp__Output | null);
}

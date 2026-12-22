using System;
using System.Net;
using Hl7.Fhir.Rest;

namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Exceptions
{
    public class OpOutcomeException : FhirOperationException
    {
        public HttpStatusCode? StatusCode { get; }

        /// <summary>
        /// True when a search (GET or POST, including a next page) failed, false for a read. A 404 or 410 on a
        /// read means the resource does not exist, but on a search it means the request itself failed.
        /// </summary>
        public bool IsSearch { get; }

        public OpOutcomeException(string message, FhirOperationException innerException, bool isSearch = false) : base(message, innerException.Status, innerException.Outcome)
        {
            StatusCode = innerException.Status;
            IsSearch = isSearch;
            Data.Add("InnerException", innerException);
        }

        public new FhirOperationException? InnerException => Data.Contains("InnerException") ? Data["InnerException"] as FhirOperationException : null;

        public override string? StackTrace => InnerException is not null ? $"{base.StackTrace}\n---> Inner Exception: {InnerException.Message}\n{InnerException.StackTrace}" : base.StackTrace;
    }
}

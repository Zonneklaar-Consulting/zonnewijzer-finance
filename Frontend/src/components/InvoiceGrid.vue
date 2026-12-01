<template>
  <div class="invoice-grid-page">

    <div v-if="loading" class="loading">
      Loading invoice data...
    </div>

    <div v-else-if="error" class="error">
      {{ error }}
    </div>

    <div v-else-if="gridData" class="invoice-grid-container">
      <!-- Header -->
      <div class="grid-info">
        <h2>Invoice Grid</h2>
        <p class="description">
          Click on any link to generate and download an invoice PDF. Corrections are included in the total for the month of their date.
        </p>
        <router-link to="/invoices/corrections" class="btn-csv-month corrections-link">Add correction</router-link>
        <div v-if="months.length" class="period-toolbar">
          <label class="period-field">
            <span>Period</span>
            <select v-model="selectedPeriodKey" class="period-select">
              <option
                v-for="m in months"
                :key="`${m.year}-${m.month}`"
                :value="`${m.year}-${m.month}`"
              >
                {{ m.name }}
              </option>
            </select>
          </label>
          <button
            type="button"
            class="btn-email-month"
            :disabled="emailBulkLoading || !monthHasEmailable"
            :title="emailMonthTitle"
            @click="openMonthEmail"
          >
            {{ emailBulkLoading ? '…' : 'Email month (all users)' }}
          </button>
          <button
            type="button"
            class="btn-csv-month"
            :disabled="csvLoading || !monthHasCsvExport"
            :title="csvMonthTitle"
            @click="downloadMonthOverviewCsv"
          >
            {{ csvLoading ? '…' : 'Download CSV' }}
          </button>
          <button
            type="button"
            class="btn-csv-month"
            :disabled="invoicesZipLoading || !monthHasCsvExport"
            :title="invoicesZipTitle"
            @click="downloadMonthInvoicesZip"
          >
            {{ invoicesZipLoading ? '…' : 'Download invoices' }}
          </button>
          <button
            type="button"
            class="btn-csv-month"
            :disabled="eboekhoudenLoading || !monthHasCsvExport"
            :title="eboekhoudenTitle"
            @click="downloadEboekhoudenCsv"
          >
            {{ eboekhoudenLoading ? '…' : 'e-Boekhouden' }}
          </button>
          <button
            type="button"
            class="btn-csv-month"
            :disabled="bankUploading || triodosBusy"
            title="Upload a headerless Triodos CSV and match incoming payments to invoices."
            @click="openBankFile"
          >
            {{ bankUploading ? '…' : 'Upload bank CSV' }}
          </button>
          <button
            type="button"
            class="btn-csv-month"
            :disabled="bankUploading || triodosBusy"
            title="Sign in with the Triodos app and import transactions from the last 2 months."
            @click="startTriodosDownload"
          >
            {{ triodosBusy && !triodosQr ? '…' : 'Download from Triodos' }}
          </button>
          <button
            type="button"
            class="btn-clear-bank"
            :disabled="bankUploading || triodosBusy || bankClearing"
            title="Remove imported bank payments and the invoice bindings made from them."
            @click="openClearBank"
          >
            Clear transactions
          </button>
          <input
            ref="bankFileInput"
            type="file"
            accept=".csv,text/csv"
            class="bank-file-input"
            @change="uploadBankCsv"
          >
        </div>
        <p v-if="bankUploadMessage" class="bank-upload-message">{{ bankUploadMessage }}</p>
        <div
          v-if="downloadedTransactions"
          class="tx-modal-backdrop"
          @click.self="closeDownloadedTransactions"
        >
          <div
            class="tx-modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="downloaded-transactions-title"
          >
            <div class="tx-modal-header">
              <h3 id="downloaded-transactions-title">Downloaded transactions</h3>
              <button type="button" class="tx-modal-close" @click="closeDownloadedTransactions">Close</button>
            </div>
            <p class="tx-modal-summary">{{ downloadedSummary }}</p>
            <p v-if="downloadedTransactions.length === 0" class="bank-empty">No transactions in this download.</p>
            <div v-else class="table-wrapper tx-modal-table">
              <table class="bank-table">
                <thead>
                  <tr>
                    <th>Date</th>
                    <th>Amount</th>
                    <th>Name</th>
                    <th>Description</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(row, index) in downloadedTransactions" :key="index">
                    <td>{{ formatBankDate(row.bookedOn) }}</td>
                    <td class="bank-amount" :class="{ 'tx-debit': row.direction === 'Debit' }">
                      {{ formatDownloadedAmount(row) }}
                    </td>
                    <td>{{ row.counterpartyName }}</td>
                    <td class="bank-description" :title="row.description">
                      {{ row.description }}
                      <span v-if="row.alreadyImported" class="tx-duplicate">Already imported</span>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>
        <div
          v-if="bankClearOpen"
          class="tx-modal-backdrop"
          @click.self="closeClearBank"
        >
          <div
            class="tx-modal bank-clear-modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="clear-bank-title"
          >
            <div class="tx-modal-header">
              <h3 id="clear-bank-title">Clear downloaded transactions?</h3>
            </div>
            <p class="tx-modal-summary">
              This removes every imported bank payment and the invoice bindings made from them.
              Invoices stay. You can import the payments again.
            </p>
            <p v-if="bankClearError" class="bank-clear-error">{{ bankClearError }}</p>
            <div class="bank-clear-actions">
              <button type="button" class="btn-csv-month" :disabled="bankClearing" @click="closeClearBank">
                Cancel
              </button>
              <button type="button" class="btn-clear-bank" :disabled="bankClearing" @click="clearDownloadedTransactions">
                {{ bankClearing ? 'Clearing…' : 'Clear transactions' }}
              </button>
            </div>
          </div>
        </div>
        <div
          v-if="emailDialog"
          class="tx-modal-backdrop"
          @click.self="closeEmailDialog"
        >
          <div
            class="tx-modal email-note-modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="email-note-title"
          >
            <div class="tx-modal-header">
              <h3 id="email-note-title">{{ emailDialogTitle }}</h3>
              <button type="button" class="tx-modal-close" @click="closeEmailDialog">Close</button>
            </div>
            <p class="tx-modal-summary">{{ emailDialogSummary }}</p>
            <label class="email-note-label" for="email-note">Message</label>
            <textarea
              id="email-note"
              v-model="emailNote"
              class="email-note"
              maxlength="2000"
              rows="5"
              placeholder="Optional. Added to the invoice email."
            />
            <div class="bank-clear-actions">
              <button type="button" class="btn-csv-month" @click="closeEmailDialog">Cancel</button>
              <button type="button" class="btn-email-month" @click="confirmEmailDialog">Send</button>
            </div>
          </div>
        </div>
        <div v-if="triodosQr" class="triodos-login">
          <img :src="triodosQrSrc" alt="Triodos login QR">
          <div>
            <p>{{ triodosHint }}</p>
            <button type="button" class="btn-csv-month" @click="cancelTriodos">Cancel</button>
          </div>
        </div>
        <section v-if="bankOpen.length || bankConfirmed.length || bankIgnored.length" class="bank-review">
          <div class="bank-review-header">
            <h3>Bank payments</h3>
            <label class="bank-hide-small">
              <input v-model="hideSmallBalances" type="checkbox">
              Hide balances under €1
            </label>
          </div>
          <p v-if="visibleBankOpen.length === 0" class="bank-empty">
            {{ bankOpen.length ? 'Balances under €1 are hidden.' : 'No unmatched incoming payments.' }}
          </p>
          <div v-else class="table-wrapper">
            <table class="bank-table">
              <thead>
                <tr>
                  <th>Date</th>
                  <th>Amount</th>
                  <th>Payer</th>
                  <th>Description</th>
                  <th>Match</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="row in visibleBankOpen" :key="row.id">
                  <td>{{ formatBankDate(row.bookedOn) }}</td>
                  <td class="bank-amount">
                    €{{ row.amount.toFixed(2) }}
                    <div v-if="hasPaymentLeft(row)" class="bank-left">€{{ Number(row.unallocatedAmount).toFixed(2) }} left</div>
                  </td>
                  <td>{{ row.counterpartyName }}</td>
                  <td class="bank-description" :title="row.description">{{ row.description }}</td>
                  <td>
                    <template v-if="showMatchSuggestion(row)">
                      <span :class="['payment-status-badge', row.suggestionKind === 'AlreadyPaid' ? 'paid' : 'pending']">{{ matchLabel(row) }}</span>
                      <div class="bank-match-detail">{{ matchDetail(row) }}</div>
                    </template>
                    <span v-else-if="!row.allocations?.length" class="bank-unmatched">No match</span>
                    <ul v-if="row.allocations?.length" class="bank-allocations">
                      <li v-for="link in row.allocations" :key="link.matchId">
                        {{ formatBalance(link.amount) }} · {{ link.userName }} · {{ link.invoiceNumber }}
                        <button
                          type="button"
                          class="btn-bank btn-bank-muted"
                          :disabled="bankBusyId === row.id"
                          @click="undoAllocation(row, link)"
                        >
                          Remove
                        </button>
                      </li>
                    </ul>
                  </td>
                  <td class="bank-actions">
                    <button
                      v-if="canConfirmSuggestion(row)"
                      type="button"
                      class="btn-bank"
                      :disabled="bankBusyId === row.id"
                      @click="confirmSuggestion(row)"
                    >
                      Confirm
                    </button>
                    <button
                      type="button"
                      class="btn-bank btn-bank-muted"
                      :disabled="bankBusyId === row.id"
                      @click="toggleBankLink(row)"
                    >
                      {{ bankLinkDraft[row.id] ? 'Close' : 'Choose invoice' }}
                    </button>
                    <button
                      type="button"
                      class="btn-bank btn-bank-muted"
                      :disabled="bankBusyId === row.id"
                      @click="ignoreBankPayment(row)"
                    >
                      Ignore
                    </button>
                    <div v-if="bankLinkDraft[row.id]" class="bank-link-form">
                      <select v-model="bankLinkDraft[row.id].userId" @change="onBankLinkUser(row.id)">
                        <option v-for="userRow in gridData" :key="userRow.user.id" :value="userRow.user.id">
                          {{ userRow.user.name }}
                        </option>
                      </select>
                      <select v-model="bankLinkDraft[row.id].periodKey" @change="onBankLinkPeriod(row.id)">
                        <option
                          v-for="invoice in invoicesForUser(bankLinkDraft[row.id].userId)"
                          :key="`${invoice.year}-${invoice.month}`"
                          :value="`${invoice.year}-${invoice.month}`"
                        >
                          {{ invoice.monthName }} · €{{ invoice.totalAmount.toFixed(2) }}
                        </option>
                      </select>
                      <div v-if="linkParts(row.id).length" class="bank-link-parts">
                        <label v-for="part in linkParts(row.id)" :key="part.key">
                          <input
                            type="checkbox"
                            :checked="isPartSelected(row.id, part.key)"
                            @change="toggleLinkPart(row.id, part.key)"
                          >
                          <span>{{ part.label }}</span>
                          <span :class="{ 'bank-part-refund': part.amount < 0 }">{{ formatBalance(part.amount) }}</span>
                        </label>
                      </div>
                      <input
                        v-model="bankLinkDraft[row.id].amount"
                        type="number"
                        step="0.01"
                        class="bank-amount-input"
                        aria-label="Amount to apply"
                        title="Negative when this payment settles a refund"
                        @input="clearLinkParts(row.id)"
                      >
                      <button
                        type="button"
                        class="btn-bank"
                        :disabled="bankBusyId === row.id || !bankLinkDraft[row.id].periodKey || !linkAmountReady(row.id)"
                        @click="confirmDraft(row)"
                      >
                        Link
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
          <details v-if="bankConfirmed.length" class="bank-fold">
            <summary>Confirmed ({{ bankConfirmed.length }})</summary>
            <ul>
              <li v-for="row in bankConfirmed" :key="row.matchId || row.id">
                {{ formatBankDate(row.bookedOn) }} · {{ formatBalance(row.allocatedAmount || row.amount) }}
                <template v-if="Math.abs(Number(row.allocatedAmount)) > 0 && Math.abs(Number(row.allocatedAmount)) < Number(row.amount)"> of €{{ row.amount.toFixed(2) }}</template>
                · {{ row.counterpartyName }}
                <span v-if="row.description" class="bank-confirmed-payment" :title="row.description">· {{ row.description }}</span>
                → {{ row.userName }} · {{ row.invoiceNumber }}
                <button type="button" class="btn-bank btn-bank-muted" :disabled="bankBusyId === row.id" @click="reopenBankPayment(row)">Undo</button>
              </li>
            </ul>
          </details>
          <details v-if="bankIgnored.length" class="bank-fold">
            <summary>Ignored ({{ bankIgnored.length }})</summary>
            <ul>
              <li v-for="row in bankIgnored" :key="row.id">
                {{ formatBankDate(row.bookedOn) }} · €{{ row.amount.toFixed(2) }} · {{ row.counterpartyName }}
                <button type="button" class="btn-bank btn-bank-muted" :disabled="bankBusyId === row.id" @click="reopenBankPayment(row)">Restore</button>
              </li>
            </ul>
          </details>
        </section>
        <details v-if="months.length" class="import-help">
          <summary>Import into e-Boekhouden</summary>
          <ol>
            <li>Select the month and download <strong>e-Boekhouden</strong>. Each row is one sent invoice. There is no total row. Users marked inactive on the users page are left out of this file and the relation file.</li>
            <li>Import the members first. On the <router-link to="/users">users page</router-link>, download <strong>e-Boekhouden</strong> and import that file under <strong>Relaties &gt; Importeren</strong>. The relation <strong>Code</strong> is the code filled in on the user, at most 13 characters, and it is the <strong>Relatie</strong> column on the invoice file. <strong>Bedrijf/Naam</strong> is the member name. Map Code, Bedrijf/Naam, BP (<strong>P</strong> for a private person), Email, Adres, Postcode, Plaats and Land. Skip existing codes unless you want to overwrite them.</li>
            <li>Open the file and fill <strong>Rekening</strong> with your debtors ledger code. <strong>Tegenrekening</strong> is already <strong>4301</strong> and <strong>Kostenplaats</strong> is already <strong>PV Warmoestuin</strong>.</li>
            <li>Go to <strong>Beheer &gt; Inrichting &gt; Mutaties importeren</strong>, choose the CSV, and continue.</li>
            <li>Map each column to the property with the same name: Datum, Mutatiesoort, Rekening, Omschrijving, Boekstuk, Bedrag excl, BTW-code, Bedrag incl, Tegenrekening, Relatie, Factuurnummer, Betalingstermijn, Kostenplaats.</li>
            <li>Check the rows. Mutatiesoort is <strong>Factuur verstuurd</strong>, the date is the first day of the next month, <strong>Boekstuk</strong> is empty, BTW-code is <strong>HOOG_VERK_21</strong> (21% sales), and the payment term is 30 days. Amounts use a comma and have no euro sign.</li>
            <li>Start the import. Rows with the same factuurnummer and the same relatie are combined into one mutation. Review the result under <strong>Boekhouden &gt; Overzichten &gt; Mutaties</strong>.</li>
          </ol>
        </details>
      </div>

      <!-- Desktop: table grid -->
      <div class="grid-wrapper desktop-grid">
        <table class="invoice-grid">
          <thead>
            <tr>
              <th class="user-column">User</th>
              <th class="balance-column" :title="balanceTitle">Balance</th>
              <th
                v-for="month in months"
                :key="`${month.year}-${month.month}`"
                class="month-column"
              >
                <div>{{ month.name }}</div>
                <div class="month-rate">€{{ month.ratePerKwh.toFixed(2) }}/kWh</div>
              </th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="userRow in gridData" :key="userRow.user.id" class="user-row">
              <td class="user-cell">
                <div class="user-info">
                  <div class="user-name">{{ userRow.user.name }}</div>
                  <div class="user-email">{{ userRow.user.email }}</div>
                </div>
              </td>
              <td class="balance-cell" :class="balanceClass(userRow.user.id)" :title="balanceTitle">
                {{ formatBalance(userBalance(userRow.user.id)) }}
              </td>
              <td
                v-for="monthData in userRow.invoices"
                :key="`${userRow.user.id}-${monthData.year}-${monthData.month}`"
                class="invoice-cell"
                :class="invoiceCellClass(userRow.user.id, monthData)"
              >
                <div class="invoice-content">
                  <template v-if="invoiceVisible(monthData)">
                    <a
                      href="#"
                      class="invoice-link"
                      @click.prevent="generatePdfInvoice(userRow.user.id, monthData.year, monthData.month)"
                    >
                      <div class="invoice-kwh">{{ monthData.hasChargingSessions ? `${monthData.totalKwh.toFixed(2)} kWh` : 'Correction' }}</div>
                      <div v-if="Number(monthData.correctionAmount)" class="invoice-correction">incl. €{{ Number(monthData.correctionAmount).toFixed(2) }}</div>
                      <div class="invoice-amount">€{{ monthData.totalAmount.toFixed(2) }}</div>
                    </a>
                    <div class="invoice-actions-area">
                      <span
                        v-if="isPartiallyPaid(userRow.user.id, monthData.year, monthData.month)"
                        class="payment-status-badge partial"
                        :title="partialTitle(userRow.user.id, monthData.year, monthData.month)"
                      >€{{ bankPaidAmount(userRow.user.id, monthData.year, monthData.month).toFixed(2) }}</span>
                      <span
                        v-else-if="isBankPaid(userRow.user.id, monthData.year, monthData.month) && !isMolliePaid(userRow.user.id, monthData.year, monthData.month)"
                        class="payment-status-badge bank"
                      >bank</span>
                      <template v-if="enableOnlinePaymentLinks && !monthData.isOngoingMonth">
                        <template v-if="getPaymentLinkState(userRow.user.id, monthData.year, monthData.month)">
                          <span :class="['payment-status-badge', getPaymentLinkState(userRow.user.id, monthData.year, monthData.month).status]">{{ getPaymentLinkState(userRow.user.id, monthData.year, monthData.month).status }}</span>
                          <a
                            v-if="canOpenPaymentLink(userRow.user.id, monthData.year, monthData.month)"
                            :href="getPaymentLinkState(userRow.user.id, monthData.year, monthData.month).checkoutUrl"
                            target="_blank" rel="noopener noreferrer" class="payment-open-link">Open</a>
                          <button
                            v-else-if="!isPaymentPaid(userRow.user.id, monthData.year, monthData.month)"
                            class="btn-payment-link"
                            :disabled="isPaymentLinkLoading(userRow.user.id, monthData.year, monthData.month)"
                            @click="handlePaymentLink(userRow.user.id, monthData.year, monthData.month)"
                          >
                            {{ isPaymentLinkLoading(userRow.user.id, monthData.year, monthData.month) ? '...' : 'New link' }}
                          </button>
                        </template>
                        <button
                          v-else
                          class="btn-payment-link"
                          :disabled="isPaymentLinkLoading(userRow.user.id, monthData.year, monthData.month)"
                          @click="handlePaymentLink(userRow.user.id, monthData.year, monthData.month)"
                        >
                          {{ isPaymentLinkLoading(userRow.user.id, monthData.year, monthData.month) ? '...' : '💳 Payment link' }}
                        </button>
                      </template>
                      <button
                        v-if="!monthData.isOngoingMonth"
                        type="button"
                        class="btn-email-invoice"
                        :disabled="isEmailLoading(userRow.user.id, monthData.year, monthData.month)"
                        @click="openInvoiceEmail(userRow.user.id, userRow.user.name, monthData.year, monthData.month)"
                      >
                        {{ isEmailLoading(userRow.user.id, monthData.year, monthData.month) ? '…' : '✉ Email' }}
                      </button>
                    </div>
                  </template>
                  <template v-else>
                    <div class="no-invoice">—</div>
                  </template>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- Mobile: user dropdown + vertical month list -->
      <div class="mobile-view">
        <div class="mobile-user-select">
          <label for="mobile-user-dropdown" class="mobile-label">Select user</label>
          <select
            id="mobile-user-dropdown"
            v-model="selectedUserId"
            class="mobile-select"
          >
            <option v-for="userRow in gridData" :key="userRow.user.id" :value="userRow.user.id">
              {{ userRow.user.name }}
            </option>
          </select>
          <p v-if="selectedUserId" class="mobile-balance" :class="balanceClass(selectedUserId)" :title="balanceTitle">
            Balance {{ formatBalance(userBalance(selectedUserId)) }}
          </p>
        </div>

        <div v-if="selectedUserRow" class="mobile-month-list">
          <div
            v-for="monthData in selectedUserRow.invoices"
            :key="`${monthData.year}-${monthData.month}`"
            class="mobile-month-row"
            :class="mobileMonthClass(selectedUserRow.user.id, monthData)"
          >
            <span class="mobile-month-name">{{ formatMonthName(monthData.year, monthData.month) }}</span>
            <template v-if="invoiceVisible(monthData)">
              <a
                href="#"
                class="mobile-invoice-link"
                @click.prevent="generatePdfInvoice(selectedUserRow.user.id, monthData.year, monthData.month)"
              >
                <span class="mobile-kwh">{{ monthData.hasChargingSessions ? `${monthData.totalKwh.toFixed(2)} kWh` : 'Correction' }}</span>
                <span v-if="Number(monthData.correctionAmount)" class="invoice-correction">incl. €{{ Number(monthData.correctionAmount).toFixed(2) }}</span>
                <span class="mobile-amount">€{{ monthData.totalAmount.toFixed(2) }}</span>
              </a>
              <div class="invoice-actions-area mobile-invoice-actions">
                <span
                  v-if="isPartiallyPaid(selectedUserRow.user.id, monthData.year, monthData.month)"
                  class="payment-status-badge partial"
                  :title="partialTitle(selectedUserRow.user.id, monthData.year, monthData.month)"
                >€{{ bankPaidAmount(selectedUserRow.user.id, monthData.year, monthData.month).toFixed(2) }}</span>
                <span
                  v-else-if="isBankPaid(selectedUserRow.user.id, monthData.year, monthData.month) && !isMolliePaid(selectedUserRow.user.id, monthData.year, monthData.month)"
                  class="payment-status-badge bank"
                >bank</span>
                <template v-if="enableOnlinePaymentLinks && !monthData.isOngoingMonth">
                  <template v-if="getPaymentLinkState(selectedUserRow.user.id, monthData.year, monthData.month)">
                    <span :class="['payment-status-badge', getPaymentLinkState(selectedUserRow.user.id, monthData.year, monthData.month).status]">{{ getPaymentLinkState(selectedUserRow.user.id, monthData.year, monthData.month).status }}</span>
                    <a
                      v-if="canOpenPaymentLink(selectedUserRow.user.id, monthData.year, monthData.month)"
                      :href="getPaymentLinkState(selectedUserRow.user.id, monthData.year, monthData.month).checkoutUrl"
                      target="_blank" rel="noopener noreferrer" class="payment-open-link">Open</a>
                    <button
                      v-else-if="!isPaymentPaid(selectedUserRow.user.id, monthData.year, monthData.month)"
                      class="btn-payment-link"
                      :disabled="isPaymentLinkLoading(selectedUserRow.user.id, monthData.year, monthData.month)"
                      @click="handlePaymentLink(selectedUserRow.user.id, monthData.year, monthData.month)"
                    >
                      {{ isPaymentLinkLoading(selectedUserRow.user.id, monthData.year, monthData.month) ? '...' : 'New link' }}
                    </button>
                  </template>
                  <button
                    v-else
                    class="btn-payment-link"
                    :disabled="isPaymentLinkLoading(selectedUserRow.user.id, monthData.year, monthData.month)"
                    @click="handlePaymentLink(selectedUserRow.user.id, monthData.year, monthData.month)"
                  >
                    {{ isPaymentLinkLoading(selectedUserRow.user.id, monthData.year, monthData.month) ? '...' : '💳 Pay' }}
                  </button>
                </template>
                <button
                  v-if="!monthData.isOngoingMonth"
                  type="button"
                  class="btn-email-invoice mobile-email"
                  :disabled="isEmailLoading(selectedUserRow.user.id, monthData.year, monthData.month)"
                  @click="openInvoiceEmail(selectedUserRow.user.id, selectedUserRow.user.name, monthData.year, monthData.month)"
                >
                  {{ isEmailLoading(selectedUserRow.user.id, monthData.year, monthData.month) ? '…' : '✉ Email' }}
                </button>
              </div>
            </template>
            <span v-else class="mobile-no-invoice">No invoice</span>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<script>
import { ref, computed, onMounted, onUnmounted } from 'vue'
import axios from 'axios'

export default {
  name: 'InvoiceGrid',
  setup() {
    const gridData = ref(null)
    const users = ref([])
    const months = ref([])
    const loading = ref(true)
    const error = ref('')
    const selectedUserId = ref(null)

    const selectedPeriodKey = ref('')
    const emailBulkLoading = ref(false)
    const emailDialog = ref(null)
    const emailNote = ref('')
    const csvLoading = ref(false)
    const invoicesZipLoading = ref(false)
    const eboekhoudenLoading = ref(false)
    const enableOnlinePaymentLinks = ref(false)
    const bankFileInput = ref(null)
    const bankUploading = ref(false)
    const bankUploadMessage = ref('')
    const bankClearOpen = ref(false)
    const bankClearing = ref(false)
    const bankClearError = ref('')
    const downloadedTransactions = ref(null)
    const downloadedSummary = ref('')
    const triodosBusy = ref(false)
    const triodosQr = ref('')
    const triodosStatus = ref('')
    const triodosSessionId = ref('')
    let triodosTimer = null
    const bankOpen = ref([])
    const hideSmallBalances = ref(true)
    const bankConfirmed = ref([])
    const bankIgnored = ref([])
    const bankBusyId = ref(null)
    const bankLinkDraft = ref({})
    const bankPaidAmounts = ref({})

    const selectedUserRow = computed(() => {
      if (!gridData.value || !selectedUserId.value) return null
      return gridData.value.find(row => row.user.id === selectedUserId.value) || null
    })

    const selectedPeriod = computed(() => {
      const parts = selectedPeriodKey.value.split('-')
      if (parts.length !== 2) return null
      const year = parseInt(parts[0], 10)
      const month = parseInt(parts[1], 10)
      if (Number.isNaN(year) || Number.isNaN(month)) return null
      return months.value.find(m => m.year === year && m.month === month) || { year, month, name: `${year}-${String(month).padStart(2, '0')}`, isOngoingMonth: false }
    })

    const invoiceVisible = (monthData) => !!(monthData?.hasInvoice || monthData?.hasChargingSessions)

    const selectedMonthInvoices = computed(() => {
      if (!selectedPeriod.value || !gridData.value?.length) return []
      const { year, month } = selectedPeriod.value
      return gridData.value
        .map(row => row.invoices.find(i => i.year === year && i.month === month))
        .filter(inv => invoiceVisible(inv))
    })

    const monthHasEmailable = computed(() =>
      !!selectedPeriod.value && !selectedPeriod.value.isOngoingMonth && selectedMonthInvoices.value.length > 0
    )

    const monthHasCsvExport = computed(() =>
      !!selectedPeriod.value && selectedMonthInvoices.value.length > 0
    )

    const emailMonthTitle = computed(() => {
      if (!selectedPeriod.value) return 'Select a period.'
      if (selectedPeriod.value.isOngoingMonth)
        return 'Email is not available for the current month until the billing period ends.'
      if (selectedMonthInvoices.value.length === 0)
        return 'No invoices to send for this period.'
      return `Email ${selectedMonthInvoices.value.length} invoice(s) for ${selectedPeriod.value.name}.`
    })

    const csvMonthTitle = computed(() => {
      if (!selectedPeriod.value) return 'Select a period.'
      if (selectedMonthInvoices.value.length === 0)
        return 'No invoices to export for this period.'
      return `Download CSV overview for ${selectedPeriod.value.name} (${selectedMonthInvoices.value.length} invoice(s)).`
    })

    const invoicesZipTitle = computed(() => {
      if (!selectedPeriod.value) return 'Select a period.'
      if (selectedMonthInvoices.value.length === 0)
        return 'No invoices to download for this period.'
      return `Download a zip of all ${selectedMonthInvoices.value.length} invoice(s) for ${selectedPeriod.value.name}.`
    })

    const eboekhoudenTitle = computed(() => {
      if (!selectedPeriod.value) return 'Select a period.'
      if (selectedMonthInvoices.value.length === 0)
        return 'No invoices to export for this period.'
      return `Download an e-Boekhouden import file for ${selectedPeriod.value.name} (${selectedMonthInvoices.value.length} invoice(s)).`
    })

    const fetchInvoicesGrid = async (options = {}) => {
      const silent = options.silent === true
      try {
        if (!silent) loading.value = true
        const token = localStorage.getItem('token')
        
        if (!token) {
          error.value = 'You must be logged in to view invoices'
          return
        }

        const response = await axios.get('/api/invoices', {
          headers: { Authorization: `Bearer ${token}` }
        })
        
        gridData.value = response.data.gridData
        users.value = response.data.users
        months.value = response.data.months
        enableOnlinePaymentLinks.value = response.data.enableOnlinePaymentLinks === true

        if (response.data.months?.length) {
          const keys = response.data.months.map(m => `${m.year}-${m.month}`)
          if (!keys.includes(selectedPeriodKey.value)) {
            const completed = response.data.months.filter(m => !m.isOngoingMonth)
            const pool = completed.length ? completed : response.data.months
            const pick = pool[pool.length - 1]
            selectedPeriodKey.value = `${pick.year}-${pick.month}`
          }
        }

        // Pre-select user for the mobile view (keep selection when refetching if still present)
        if (response.data.gridData && response.data.gridData.length > 0) {
          const prev = selectedUserId.value
          const still = prev != null && response.data.gridData.some(r => r.user.id === prev)
          selectedUserId.value = still ? prev : response.data.gridData[0].user.id
        }

        await fetchExistingPayments()
        
      } catch (err) {
        console.error('Failed to fetch invoices:', err)
        if (err.response?.status === 401) {
          error.value = 'Unauthorized. Please log in again.'
        } else {
          error.value = 'Failed to load invoices. Please try again later.'
        }
      } finally {
        if (!silent) loading.value = false
      }
    }

    const generatePdfInvoice = async (userId, year, month) => {
      try {
        const token = localStorage.getItem('token')
        const response = await axios.get(`/api/invoices/${userId}/${year}/${month}`, {
          headers: { Authorization: `Bearer ${token}` },
          responseType: 'blob'
        })
        
        const blob = new Blob([response.data], { type: 'application/pdf' })
        const url = window.URL.createObjectURL(blob)
        const link = document.createElement('a')
        link.href = url
        link.download = `Invoice_User${userId}_${year}-${String(month).padStart(2, '0')}.pdf`
        document.body.appendChild(link)
        link.click()
        document.body.removeChild(link)
        window.URL.revokeObjectURL(url)
        
      } catch (err) {
        console.error('Failed to generate invoice:', err)
        alert(err.response?.data?.message || 'Failed to generate invoice PDF')
      }
    }

    const formatMonthName = (year, month) => {
      return new Date(year, month - 1, 1).toLocaleDateString('en-US', { month: 'long', year: 'numeric' })
    }

    // Payment links state: keyed by `${userId}_${year}_${month}`
    const paymentLinks = ref({})
    const paymentLinksLoading = ref({})
    const emailLoading = ref({})
    const normalizePaymentStatus = (status) =>
      String(status || '').trim().toLowerCase().replace(/^state/, '')

    const paymentLinkKey = (userId, year, month) => `${userId}_${year}_${month}`

    const getPaymentLinkState = (userId, year, month) =>
      paymentLinks.value[paymentLinkKey(userId, year, month)] || null

    const canOpenPaymentLink = (userId, year, month) => {
      const state = getPaymentLinkState(userId, year, month)
      if (!state?.checkoutUrl) return false
      return state.status === 'open' || state.status === 'pending'
    }

    const isMolliePaid = (userId, year, month) => {
      const state = getPaymentLinkState(userId, year, month)
      return state?.status === 'paid'
    }

    const cents = (value) => Math.round(Number(value) * 100)

    const invoiceTotal = (userId, year, month) => {
      const row = gridData.value?.find(entry => entry.user.id === userId)
      const invoice = row?.invoices?.find(item => item.year === year && item.month === month)
      return invoiceVisible(invoice) ? invoice.totalAmount : null
    }

    const bankPaidAmount = (userId, year, month) =>
      bankPaidAmounts.value[paymentLinkKey(userId, year, month)] || 0

    const isBankPaid = (userId, year, month) => {
      const total = invoiceTotal(userId, year, month)
      const paid = bankPaidAmount(userId, year, month)
      if (total == null || total === 0) return false
      if (total > 0) return paid > 0 && cents(paid) >= cents(total)
      return paid < 0 && cents(paid) <= cents(total)
    }

    const isPartiallyPaid = (userId, year, month) => {
      if (isMolliePaid(userId, year, month)) return false
      const total = invoiceTotal(userId, year, month)
      const paid = bankPaidAmount(userId, year, month)
      if (total == null || total === 0 || paid === 0) return false
      if (total > 0) return paid > 0 && cents(paid) < cents(total)
      return paid < 0 && cents(paid) > cents(total)
    }

    const isPaymentPaid = (userId, year, month) =>
      isMolliePaid(userId, year, month) || isBankPaid(userId, year, month)

    const brusselsYearMonth = () => {
      const parts = new Intl.DateTimeFormat('en-GB', {
        timeZone: 'Europe/Brussels',
        year: 'numeric',
        month: 'numeric'
      }).formatToParts(new Date())
      return {
        year: Number(parts.find(part => part.type === 'year').value),
        month: Number(parts.find(part => part.type === 'month').value)
      }
    }

    // Invoices for a month go out during the next month. The balance stops at the
    // month before last, so the current month and the unsent previous month stay out.
    const lastBalanceMonth = () => {
      const now = brusselsYearMonth()
      const month = now.month - 2
      return month >= 1
        ? { year: now.year, month }
        : { year: now.year - 1, month: month + 12 }
    }

    const countsTowardBalance = (invoice) => {
      if (!invoiceVisible(invoice)) return false
      const cutoff = lastBalanceMonth()
      return invoice.year < cutoff.year || (invoice.year === cutoff.year && invoice.month <= cutoff.month)
    }

    const balanceTitle = computed(() => {
      const cutoff = lastBalanceMonth()
      const name = new Date(cutoff.year, cutoff.month - 1, 1).toLocaleDateString('en-US', { month: 'long', year: 'numeric' })
      return `Invoices through ${name}`
    })

    const userBalance = (userId) => {
      const id = Number(userId)
      const row = gridData.value?.find(entry => entry.user.id === id)
      if (!row) return 0
      return row.invoices.reduce((sum, invoice) => {
        if (!countsTowardBalance(invoice)) return sum
        const bank = bankPaidAmount(id, invoice.year, invoice.month)
        const covered = isMolliePaid(id, invoice.year, invoice.month) && bank <= invoice.totalAmount
          ? invoice.totalAmount
          : bank
        return sum + invoice.totalAmount - covered
      }, 0)
    }

    const formatBalance = (value) => {
      const cents = Math.round(Number(value) * 100)
      const text = `€${(Math.abs(cents) / 100).toFixed(2)}`
      return cents < 0 ? `−${text}` : text
    }

    const balanceClass = (userId) => {
      const cents = Math.round(userBalance(userId) * 100)
      if (cents > 0) return 'balance-due'
      if (cents < 0) return 'balance-credit'
      return 'balance-settled'
    }

    const hasPaymentLeft = (row) => {
      const left = Number(row.unallocatedAmount)
      const total = Number(row.amount)
      return left > 0 && left < total - 0.001
    }

    const paymentBalanceCents = (row) => {
      const left = Number(row.unallocatedAmount)
      const amount = Number.isFinite(left) ? left : Number(row.amount)
      return Math.round(amount * 100)
    }

    const visibleBankOpen = computed(() => {
      if (!hideSmallBalances.value) return bankOpen.value
      return bankOpen.value.filter(row => paymentBalanceCents(row) >= 100)
    })

    const invoiceCellClass = (userId, monthData) => ({
      'invoice-cell-paid': isPaymentPaid(userId, monthData.year, monthData.month),
      'invoice-cell-partial': isPartiallyPaid(userId, monthData.year, monthData.month)
    })

    const mobileMonthClass = (userId, monthData) => ({
      'mobile-month-row-paid': isPaymentPaid(userId, monthData.year, monthData.month),
      'mobile-month-row-partial': isPartiallyPaid(userId, monthData.year, monthData.month)
    })

    const partialTitle = (userId, year, month) => {
      const total = invoiceTotal(userId, year, month)
      const paid = bankPaidAmount(userId, year, month)
      if (total == null) return ''
      const label = total < 0 ? 'Refunded' : 'Paid'
      return `${label} ${formatBalance(paid)} of ${formatBalance(total)}`
    }

    const isPaymentLinkLoading = (userId, year, month) =>
      !!paymentLinksLoading.value[paymentLinkKey(userId, year, month)]

    const isEmailLoading = (userId, year, month) =>
      !!emailLoading.value[paymentLinkKey(userId, year, month)]

    const emailDialogTitle = computed(() => {
      if (!emailDialog.value) return ''
      return emailDialog.value.kind === 'month'
        ? `Email invoices for ${emailDialog.value.label}`
        : `Email invoice to ${emailDialog.value.label}`
    })

    const emailDialogSummary = computed(() => {
      if (!emailDialog.value) return ''
      if (emailDialog.value.kind === 'month')
        return `The message is added to each of the ${emailDialog.value.count} emails. Leave it empty to send the usual text.`
      return 'The message is added to this invoice email. Leave it empty to send the usual text.'
    })

    const openMonthEmail = () => {
      if (!selectedPeriod.value || !monthHasEmailable.value) return
      emailDialog.value = {
        kind: 'month',
        year: selectedPeriod.value.year,
        month: selectedPeriod.value.month,
        label: selectedPeriod.value.name,
        count: selectedMonthInvoices.value.length
      }
    }

    const openInvoiceEmail = (userId, name, year, month) => {
      emailDialog.value = {
        kind: 'one',
        userId,
        year,
        month,
        label: name || 'this user'
      }
    }

    const closeEmailDialog = () => {
      emailDialog.value = null
    }

    const confirmEmailDialog = async () => {
      const pending = emailDialog.value
      const message = emailNote.value.trim()
      emailDialog.value = null
      if (!pending) return
      if (pending.kind === 'month')
        await sendMonthEmails(pending.year, pending.month, pending.label, message)
      else
        await sendInvoiceEmail(pending.userId, pending.year, pending.month, message)
    }

    const sendInvoiceEmail = async (userId, year, month, message) => {
      const key = paymentLinkKey(userId, year, month)
      emailLoading.value = { ...emailLoading.value, [key]: true }
      try {
        const token = localStorage.getItem('token')
        const response = await axios.post(`/api/invoices/${userId}/${year}/${month}/send-email`, { message }, {
          headers: { Authorization: `Bearer ${token}` }
        })
        alert(response.data?.message || 'Invoice sent by email.')
      } catch (err) {
        console.error('Failed to send invoice email:', err)
        const msg = err.response?.data?.message || err.response?.data || 'Failed to send invoice email'
        alert(typeof msg === 'string' ? msg : JSON.stringify(msg))
      } finally {
        emailLoading.value = { ...emailLoading.value, [key]: false }
      }
    }

    const handlePaymentLink = async (userId, year, month) => {
      const key = paymentLinkKey(userId, year, month)
      paymentLinksLoading.value = { ...paymentLinksLoading.value, [key]: true }
      try {
        const token = localStorage.getItem('token')
        const response = await axios.post(`/api/invoices/${userId}/${year}/${month}/payment-link`, null, {
          headers: { Authorization: `Bearer ${token}` }
        })
        paymentLinks.value = {
          ...paymentLinks.value,
          [key]: {
            ...response.data,
            status: normalizePaymentStatus(response.data.status)
          }
        }
        window.open(response.data.checkoutUrl, '_blank', 'noopener,noreferrer')
      } catch (err) {
        console.error('Failed to create payment link:', err)
        alert(err.response?.data || 'Failed to create payment link')
      } finally {
        paymentLinksLoading.value = { ...paymentLinksLoading.value, [key]: false }
      }
    }

    const sendMonthEmails = async (year, month, name, message) => {
      emailBulkLoading.value = true
      try {
        const token = localStorage.getItem('token')
        const response = await axios.post('/api/invoices/send-email', { year, month, message }, {
          headers: { Authorization: `Bearer ${token}` }
        })
        const data = response.data || {}
        const lines = [data.message || `Sent ${data.sent ?? 0} invoice(s) for ${name}.`]
        if (data.skippedNoEmail)
          lines.push(`Skipped (no email): ${data.skippedNoEmail}`)
        if (data.failed)
          lines.push(`Failed: ${data.failed}`)
        const failedRows = (data.results || []).filter(r => r.status === 'failed')
        for (const row of failedRows.slice(0, 8))
          lines.push(`- ${row.email || `user ${row.appUserId}`}: ${row.detail || 'failed'}`)
        alert(lines.join('\n'))
      } catch (err) {
        console.error('Failed to send month invoices:', err)
        const msg = err.response?.data?.message || err.response?.data || 'Failed to send invoice emails'
        alert(typeof msg === 'string' ? msg : JSON.stringify(msg))
      } finally {
        emailBulkLoading.value = false
      }
    }

    const downloadMonthOverviewCsv = async () => {
      if (!selectedPeriod.value) {
        alert('Select a period.')
        return
      }
      const { year, month } = selectedPeriod.value
      csvLoading.value = true
      try {
        const token = localStorage.getItem('token')
        const response = await axios.get(`/api/invoices/${year}/${month}/overview.csv`, {
          headers: { Authorization: `Bearer ${token}` },
          responseType: 'blob'
        })
        const blob = new Blob([response.data], { type: 'text/csv;charset=utf-8' })
        const url = window.URL.createObjectURL(blob)
        const link = document.createElement('a')
        link.href = url
        link.download = `InvoiceOverview_${year}-${String(month).padStart(2, '0')}.csv`
        document.body.appendChild(link)
        link.click()
        document.body.removeChild(link)
        window.URL.revokeObjectURL(url)
      } catch (err) {
        console.error('CSV overview download failed:', err)
        let msg = 'Failed to download CSV overview'
        if (err.response?.data instanceof Blob) {
          try {
            msg = await err.response.data.text()
          } catch {
            /* keep default */
          }
        } else {
          msg = err.response?.data?.message || err.response?.data || err.message || msg
        }
        alert(typeof msg === 'string' ? msg : JSON.stringify(msg))
      } finally {
        csvLoading.value = false
      }
    }

    const downloadMonthInvoicesZip = async () => {
      if (!selectedPeriod.value) {
        alert('Select a period.')
        return
      }
      const { year, month } = selectedPeriod.value
      invoicesZipLoading.value = true
      try {
        const token = localStorage.getItem('token')
        const response = await axios.get(`/api/invoices/${year}/${month}/invoices.zip`, {
          headers: { Authorization: `Bearer ${token}` },
          responseType: 'blob'
        })
        const blob = new Blob([response.data], { type: 'application/zip' })
        const url = window.URL.createObjectURL(blob)
        const link = document.createElement('a')
        link.href = url
        link.download = `Invoices_${year}-${String(month).padStart(2, '0')}.zip`
        document.body.appendChild(link)
        link.click()
        document.body.removeChild(link)
        window.URL.revokeObjectURL(url)
      } catch (err) {
        console.error('Invoice zip download failed:', err)
        let msg = 'Failed to download invoices'
        if (err.response?.data instanceof Blob) {
          try {
            msg = await err.response.data.text()
          } catch {
            /* keep default */
          }
        } else {
          msg = err.response?.data?.message || err.response?.data || err.message || msg
        }
        alert(typeof msg === 'string' ? msg : JSON.stringify(msg))
      } finally {
        invoicesZipLoading.value = false
      }
    }

    const downloadEboekhoudenCsv = async () => {
      if (!selectedPeriod.value) {
        alert('Select a period.')
        return
      }
      const { year, month } = selectedPeriod.value
      eboekhoudenLoading.value = true
      try {
        const token = localStorage.getItem('token')
        const response = await axios.get(`/api/invoices/${year}/${month}/eboekhouden.csv`, {
          headers: { Authorization: `Bearer ${token}` },
          responseType: 'blob'
        })
        const blob = new Blob([response.data], { type: 'text/csv;charset=utf-8' })
        const url = window.URL.createObjectURL(blob)
        const link = document.createElement('a')
        link.href = url
        link.download = `eboekhouden_${year}-${String(month).padStart(2, '0')}.csv`
        document.body.appendChild(link)
        link.click()
        document.body.removeChild(link)
        window.URL.revokeObjectURL(url)
      } catch (err) {
        console.error('e-Boekhouden CSV download failed:', err)
        let msg = 'Failed to download e-Boekhouden CSV'
        if (err.response?.data instanceof Blob) {
          try {
            msg = await err.response.data.text()
          } catch {
            /* keep default */
          }
        } else {
          msg = err.response?.data?.message || err.response?.data || err.message || msg
        }
        alert(typeof msg === 'string' ? msg : JSON.stringify(msg))
      } finally {
        eboekhoudenLoading.value = false
      }
    }

    const fetchExistingPayments = async () => {
      try {
        const token = localStorage.getItem('token')
        if (!token) return
        const response = await axios.get('/api/invoices/payments', {
          headers: { Authorization: `Bearer ${token}` }
        })
        const map = {}
        for (const p of response.data) {
          map[paymentLinkKey(p.appUserId, p.year, p.month)] = {
            checkoutUrl: p.checkoutUrl,
            paymentId: p.molliePaymentId,
            status: normalizePaymentStatus(p.status)
          }
        }
        paymentLinks.value = map
      } catch (err) {
        console.error('Failed to load existing payments:', err)
      }
    }

    const applyBankReview = (review) => {
      bankOpen.value = review?.open || []
      bankConfirmed.value = review?.confirmed || []
      bankIgnored.value = review?.ignored || []
      const paid = {}
      const addPaid = (userId, year, month, amount) => {
        if (userId == null || year == null || month == null) return
        const key = paymentLinkKey(userId, year, month)
        paid[key] = (paid[key] || 0) + Number(amount)
      }
      for (const row of bankConfirmed.value)
        addPaid(row.appUserId, row.year, row.month, row.allocatedAmount ?? row.amount)
      for (const row of bankOpen.value)
        for (const link of row.allocations || [])
          addPaid(link.appUserId, link.year, link.month, link.amount)
      bankPaidAmounts.value = paid
    }

    const fetchBankReview = async () => {
      try {
        const token = localStorage.getItem('token')
        if (!token) return
        const response = await axios.get('/api/invoices/bank-transactions', {
          headers: { Authorization: `Bearer ${token}` }
        })
        applyBankReview(response.data)
      } catch (err) {
        console.error('Failed to load bank payments:', err)
      }
    }

    const apiMessage = (err, fallback) => {
      const data = err.response?.data
      if (!data) return fallback
      if (typeof data === 'string') return data
      return data.message || fallback
    }

    const authHeaders = () => ({ Authorization: `Bearer ${localStorage.getItem('token')}` })

    const triodosHint = computed(() => {
      if (triodosStatus.value === 'scanned') return 'Confirm the login in the Triodos app.'
      return 'Open the Triodos app, tap the QR button, and scan this code.'
    })

    const triodosQrSrc = computed(() =>
      triodosQr.value ? `data:image/png;base64,${triodosQr.value}` : ''
    )

    const stopTriodosPoll = () => {
      if (triodosTimer) {
        clearInterval(triodosTimer)
        triodosTimer = null
      }
    }

    const finishTriodos = (message) => {
      stopTriodosPoll()
      triodosQr.value = ''
      triodosStatus.value = ''
      triodosSessionId.value = ''
      triodosBusy.value = false
      if (message) bankUploadMessage.value = message
    }

    const describeImport = (data) => {
      const imported = data.imported ?? 0
      const duplicates = data.duplicates ?? 0
      const skipped = data.skipped ?? 0
      const parts = [`Imported ${imported} row${imported === 1 ? '' : 's'}.`]
      if (duplicates) parts.push(`${duplicates} already imported.`)
      if (skipped) parts.push(`${skipped} row${skipped === 1 ? '' : 's'} skipped.`)
      return parts.join(' ')
    }

    const importTriodosCsv = async () => {
      stopTriodosPoll()
      triodosQr.value = ''
      bankUploadMessage.value = 'Downloading transactions…'
      try {
        const response = await axios.post(
          `/api/invoices/triodos/sessions/${triodosSessionId.value}/import`,
          null,
          { headers: authHeaders() }
        )
        applyBankReview(response.data.review)
        openDownloadedTransactions(response.data)
        finishTriodos(describeImport(response.data))
      } catch (err) {
        console.error('Failed to download Triodos transactions:', err)
        finishTriodos(apiMessage(err, 'Failed to download the Triodos transactions.'))
      }
    }

    const pollTriodos = async () => {
      if (!triodosSessionId.value) return
      try {
        const response = await axios.get(
          `/api/invoices/triodos/sessions/${triodosSessionId.value}`,
          { headers: authHeaders() }
        )
        const status = response.data.status
        triodosStatus.value = status
        if (response.data.qrImage) triodosQr.value = response.data.qrImage
        if (status === 'ready') {
          await importTriodosCsv()
          return
        }
        if (status === 'expired' || status === 'cancelled' || status === 'error') {
          finishTriodos(response.data.message || 'The Triodos login stopped. Start again.')
        }
      } catch (err) {
        console.error('Failed to check Triodos login:', err)
        finishTriodos(apiMessage(err, 'The Triodos login expired. Start again.'))
      }
    }

    const startTriodosDownload = async () => {
      stopTriodosPoll()
      triodosBusy.value = true
      triodosQr.value = ''
      bankUploadMessage.value = ''
      try {
        const response = await axios.post('/api/invoices/triodos/sessions', null, {
          headers: authHeaders()
        })
        triodosSessionId.value = response.data.sessionId
        triodosStatus.value = response.data.status
        triodosQr.value = response.data.qrImage || ''
        triodosTimer = setInterval(pollTriodos, 2000)
      } catch (err) {
        console.error('Failed to start Triodos login:', err)
        finishTriodos(apiMessage(err, 'Failed to start the Triodos login.'))
      }
    }

    const cancelTriodos = async () => {
      const id = triodosSessionId.value
      finishTriodos('')
      if (!id) return
      try {
        await axios.delete(`/api/invoices/triodos/sessions/${id}`, { headers: authHeaders() })
      } catch (err) {
        console.error('Failed to cancel Triodos login:', err)
      }
    }

    const openDownloadedTransactions = (data) => {
      downloadedSummary.value = describeImport(data)
      downloadedTransactions.value = data.transactions || []
    }

    const closeDownloadedTransactions = () => {
      downloadedTransactions.value = null
    }

    const formatDownloadedAmount = (row) => {
      const amount = `€${Number(row.amount).toFixed(2)}`
      return row.direction === 'Debit' ? `−${amount}` : amount
    }

    const openClearBank = () => {
      bankClearError.value = ''
      bankClearOpen.value = true
    }

    const closeClearBank = () => {
      if (bankClearing.value) return
      bankClearOpen.value = false
      bankClearError.value = ''
    }

    const clearDownloadedTransactions = async () => {
      bankClearing.value = true
      bankClearError.value = ''
      try {
        const response = await axios.post(
          '/api/invoices/bank-transactions/clear',
          { confirm: true },
          { headers: authHeaders() }
        )
        applyBankReview(response.data.review)
        closeDownloadedTransactions()
        bankClearOpen.value = false
        const transactions = response.data.transactions ?? 0
        const bindings = response.data.bindings ?? 0
        bankUploadMessage.value = `Cleared ${transactions} transaction${transactions === 1 ? '' : 's'} and ${bindings} binding${bindings === 1 ? '' : 's'}.`
      } catch (err) {
        console.error('Failed to clear bank transactions:', err)
        bankClearError.value = apiMessage(err, 'Failed to clear the downloaded transactions.')
      } finally {
        bankClearing.value = false
      }
    }

    const openBankFile = () => {
      if (bankFileInput.value) {
        bankFileInput.value.value = ''
        bankFileInput.value.click()
      }
    }

    const uploadBankCsv = async (event) => {
      const file = event.target.files?.[0]
      if (!file) return
      bankUploading.value = true
      bankUploadMessage.value = ''
      try {
        const token = localStorage.getItem('token')
        const body = new FormData()
        body.append('file', file)
        const response = await axios.post('/api/invoices/bank-csv', body, {
          headers: { Authorization: `Bearer ${token}` }
        })
        applyBankReview(response.data.review)
        bankUploadMessage.value = describeImport(response.data)
      } catch (err) {
        console.error('Failed to upload bank CSV:', err)
        bankUploadMessage.value = apiMessage(err, 'Failed to upload the bank CSV.')
      } finally {
        bankUploading.value = false
      }
    }

    const formatBankDate = (value) => {
      if (!value) return ''
      const [year, month, day] = String(value).slice(0, 10).split('-')
      if (!year || !month || !day) return value
      return `${day}-${month}-${year}`
    }

    const matchLabel = (row) => {
      if (row.suggestionKind === 'Certain') return 'Certain'
      if (row.suggestionKind === 'Suggested') return 'Suggested'
      if (row.suggestionKind === 'Partial') return 'Partial'
      if (row.suggestionKind === 'Split') return 'Split'
      if (row.suggestionKind === 'AlreadyPaid') return 'Already paid'
      return row.suggestionKind
    }

    const matchDetail = (row) => {
      if (row.shares?.length > 1) {
        return row.shares
          .map(share => `${share.userName} · ${share.invoiceNumber} · €${Number(share.amount).toFixed(2)}`)
          .join(' + ')
      }
      if (!row.userName) return ''
      const when = row.year && row.month ? formatMonthName(row.year, row.month) : ''
      const amount = row.invoiceAmount != null ? `€${Number(row.invoiceAmount).toFixed(2)}` : ''
      return [row.userName, when, row.invoiceNumber, amount].filter(Boolean).join(' · ')
    }

    const showMatchSuggestion = (row) =>
      !!row.suggestionKind && !(row.suggestionKind === 'AlreadyPaid' && row.allocations?.length)

    const canConfirmSuggestion = (row) =>
      (row.suggestionKind === 'Certain' || row.suggestionKind === 'Suggested' || row.suggestionKind === 'Partial' || row.suggestionKind === 'Split')
      && (row.shares?.length > 1 || (row.appUserId != null && row.year != null && row.month != null))

    const invoicesForUser = (userId) => {
      const row = gridData.value?.find(entry => entry.user.id === Number(userId))
      if (!row) return []
      return row.invoices.filter(invoice => invoiceVisible(invoice))
    }

    const toggleBankLink = (row) => {
      if (bankLinkDraft.value[row.id]) {
        const next = { ...bankLinkDraft.value }
        delete next[row.id]
        bankLinkDraft.value = next
        return
      }
      const userId = row.appUserId || gridData.value?.[0]?.user.id || ''
      const invoices = invoicesForUser(userId)
      const preferred = invoices.find(invoice => invoice.year === row.year && invoice.month === row.month) || invoices[0]
      const draft = {
        userId,
        periodKey: preferred ? `${preferred.year}-${preferred.month}` : '',
        amount: '',
        selected: []
      }
      applySuggestedAmount(row, draft)
      bankLinkDraft.value = {
        ...bankLinkDraft.value,
        [row.id]: draft
      }
    }

    const suggestedLinkAmount = (row, draft) => {
      const left = Number(row.unallocatedAmount ?? row.amount)
      const [year, month] = String(draft.periodKey || '').split('-').map(Number)
      const invoice = invoicesForUser(draft.userId).find(item => item.year === year && item.month === month)
      if (!invoice || !year || !month) return left > 0 ? left.toFixed(2) : ''
      const outstanding = Number(invoice.totalAmount) - bankPaidAmount(draft.userId, year, month)
      if (outstanding < 0) {
        const refund = Math.max(outstanding, left > 0 ? -left : outstanding)
        return refund < 0 ? refund.toFixed(2) : ''
      }
      if (!(left > 0) || !(outstanding > 0)) return ''
      const amount = Math.min(left, outstanding)
      return amount > 0 ? amount.toFixed(2) : ''
    }

    const linkAmountReady = (rowId) => {
      const value = Number(bankLinkDraft.value[rowId]?.amount)
      return Number.isFinite(value) && value !== 0
    }

    const onBankLinkUser = (rowId) => {
      const draft = bankLinkDraft.value[rowId]
      if (!draft) return
      const invoices = invoicesForUser(draft.userId)
      const still = invoices.some(invoice => `${invoice.year}-${invoice.month}` === draft.periodKey)
      if (!still) {
        bankLinkDraft.value = {
          ...bankLinkDraft.value,
          [rowId]: {
            ...draft,
            periodKey: invoices[0] ? `${invoices[0].year}-${invoices[0].month}` : ''
          }
        }
      }
      refreshLinkAmount(rowId)
    }

    const onBankLinkPeriod = (rowId) => refreshLinkAmount(rowId)

    const invoiceParts = (userId, periodKey) => {
      const [year, month] = String(periodKey || '').split('-').map(Number)
      const invoice = invoicesForUser(userId).find(item => item.year === year && item.month === month)
      if (!invoice?.corrections?.length) return []
      const parts = []
      const energy = Number(invoice.energyAmount)
      if (energy !== 0)
        parts.push({ key: 'charge', label: 'Charge', amount: energy })
      for (const correction of invoice.corrections)
        parts.push({
          key: `c-${correction.id}`,
          label: correction.description || 'Correction',
          amount: Number(correction.amount)
        })
      return parts
    }

    const linkParts = (rowId) => {
      const draft = bankLinkDraft.value[rowId]
      if (!draft) return []
      return invoiceParts(draft.userId, draft.periodKey)
    }

    const selectPartsForAmount = (parts, amountText) => {
      const target = Math.round(Number(amountText) * 100)
      if (!parts.length || !Number.isFinite(target)) return []
      const count = parts.length
      if (count > 16) return []
      let best = []
      for (let mask = 1; mask < (1 << count); mask++) {
        let sum = 0
        const keys = []
        for (let index = 0; index < count; index++) {
          if ((mask & (1 << index)) === 0) continue
          sum += Math.round(parts[index].amount * 100)
          keys.push(parts[index].key)
        }
        if (sum === target && keys.length > best.length)
          best = keys
      }
      return best
    }

    const applySuggestedAmount = (row, draft) => {
      const amount = suggestedLinkAmount(row, draft)
      const parts = invoiceParts(draft.userId, draft.periodKey)
      draft.selected = selectPartsForAmount(parts, amount)
      draft.amount = amount
    }

    const refreshLinkAmount = (rowId) => {
      const draft = bankLinkDraft.value[rowId]
      const row = bankOpen.value.find(item => item.id === rowId)
      if (!draft || !row) return
      const next = { ...draft }
      applySuggestedAmount(row, next)
      bankLinkDraft.value = {
        ...bankLinkDraft.value,
        [rowId]: next
      }
    }

    const isPartSelected = (rowId, key) =>
      (bankLinkDraft.value[rowId]?.selected || []).includes(key)

    const toggleLinkPart = (rowId, key) => {
      const draft = bankLinkDraft.value[rowId]
      if (!draft) return
      const parts = invoiceParts(draft.userId, draft.periodKey)
      const selected = new Set(draft.selected || [])
      if (selected.has(key)) selected.delete(key)
      else selected.add(key)
      const sum = parts
        .filter(part => selected.has(part.key))
        .reduce((total, part) => total + part.amount, 0)
      const rounded = Math.round(sum * 100) / 100
      bankLinkDraft.value = {
        ...bankLinkDraft.value,
        [rowId]: {
          ...draft,
          selected: [...selected],
          amount: rounded !== 0 ? rounded.toFixed(2) : ''
        }
      }
    }

    const clearLinkParts = (rowId) => {
      const draft = bankLinkDraft.value[rowId]
      if (!draft?.selected?.length) return
      draft.selected = []
    }

    const confirmBankMatch = async (row, appUserId, year, month, amount) => {
      bankBusyId.value = row.id
      try {
        const token = localStorage.getItem('token')
        const body = {
          appUserId: Number(appUserId),
          year: Number(year),
          month: Number(month)
        }
        if (amount != null && amount !== '') body.amount = Number(amount)
        const response = await axios.post(`/api/invoices/bank-transactions/${row.id}/confirm`, body, {
          headers: { Authorization: `Bearer ${token}` }
        })
        applyBankReview(response.data)
        const next = { ...bankLinkDraft.value }
        delete next[row.id]
        bankLinkDraft.value = next
        bankUploadMessage.value = ''
      } catch (err) {
        console.error('Failed to confirm bank match:', err)
        bankUploadMessage.value = apiMessage(err, 'Failed to match the payment.')
      } finally {
        bankBusyId.value = null
      }
    }

    const confirmSuggestion = async (row) => {
      if (row.shares?.length > 1) {
        bankBusyId.value = row.id
        try {
          const token = localStorage.getItem('token')
          let review = null
          for (const share of row.shares) {
            const response = await axios.post(`/api/invoices/bank-transactions/${row.id}/confirm`, {
              appUserId: Number(share.userId),
              year: Number(share.year),
              month: Number(share.month),
              amount: Number(share.amount)
            }, {
              headers: { Authorization: `Bearer ${token}` }
            })
            review = response.data
            applyBankReview(review)
          }
          bankUploadMessage.value = ''
        } catch (err) {
          console.error('Failed to confirm bank match:', err)
          bankUploadMessage.value = apiMessage(err, 'Failed to match the payment.')
        } finally {
          bankBusyId.value = null
        }
        return
      }
      return confirmBankMatch(row, row.appUserId, row.year, row.month)
    }

    const confirmDraft = (row) => {
      const draft = bankLinkDraft.value[row.id]
      if (!draft?.periodKey) return
      const [year, month] = draft.periodKey.split('-')
      return confirmBankMatch(row, draft.userId, year, month, draft.amount)
    }

    const postBankAction = async (row, action) => {
      bankBusyId.value = row.id
      try {
        const token = localStorage.getItem('token')
        const query = row.matchId ? `?matchId=${row.matchId}` : ''
        const response = await axios.post(`/api/invoices/bank-transactions/${row.id}/${action}${query}`, null, {
          headers: { Authorization: `Bearer ${token}` }
        })
        applyBankReview(response.data)
      } catch (err) {
        console.error(`Failed to ${action} bank payment:`, err)
        bankUploadMessage.value = apiMessage(err, 'Failed to update the payment.')
      } finally {
        bankBusyId.value = null
      }
    }

    const ignoreBankPayment = (row) => postBankAction(row, 'ignore')
    const reopenBankPayment = (row) => postBankAction(row, 'reopen')
    const undoAllocation = (payment, link) => postBankAction({ id: payment.id, matchId: link.matchId }, 'reopen')

    onMounted(() => {
      fetchInvoicesGrid()
      fetchBankReview()
    })

    onUnmounted(() => {
      stopTriodosPoll()
    })

    return {
      gridData,
      users,
      months,
      loading,
      error,
      selectedUserId,
      selectedUserRow,
      formatMonthName,
      generatePdfInvoice,
      paymentLinks,
      getPaymentLinkState,
      canOpenPaymentLink,
      isPaymentPaid,
      isPartiallyPaid,
      bankPaidAmount,
      userBalance,
      balanceTitle,
      formatBalance,
      balanceClass,
      hasPaymentLeft,
      partialTitle,
      invoiceCellClass,
      mobileMonthClass,
      isPaymentLinkLoading,
      isEmailLoading,
      emailDialog,
      emailNote,
      emailDialogTitle,
      emailDialogSummary,
      openMonthEmail,
      openInvoiceEmail,
      closeEmailDialog,
      confirmEmailDialog,
      sendInvoiceEmail,
      handlePaymentLink,
      selectedPeriodKey,
      emailBulkLoading,
      csvLoading,
      invoicesZipLoading,
      eboekhoudenLoading,
      monthHasEmailable,
      monthHasCsvExport,
      emailMonthTitle,
      csvMonthTitle,
      invoicesZipTitle,
      eboekhoudenTitle,
      sendMonthEmails,
      downloadMonthOverviewCsv,
      downloadMonthInvoicesZip,
      downloadEboekhoudenCsv,
      enableOnlinePaymentLinks,
      bankFileInput,
      bankUploading,
      bankUploadMessage,
      bankClearOpen,
      bankClearing,
      bankClearError,
      openClearBank,
      closeClearBank,
      clearDownloadedTransactions,
      downloadedTransactions,
      downloadedSummary,
      closeDownloadedTransactions,
      formatDownloadedAmount,
      triodosBusy,
      triodosQr,
      triodosQrSrc,
      triodosHint,
      startTriodosDownload,
      cancelTriodos,
      bankOpen,
      hideSmallBalances,
      visibleBankOpen,
      bankConfirmed,
      bankIgnored,
      bankBusyId,
      bankLinkDraft,
      openBankFile,
      uploadBankCsv,
      formatBankDate,
      matchLabel,
      matchDetail,
      showMatchSuggestion,
      canConfirmSuggestion,
      invoicesForUser,
      toggleBankLink,
      onBankLinkUser,
      onBankLinkPeriod,
      linkParts,
      linkAmountReady,
      isPartSelected,
      toggleLinkPart,
      clearLinkParts,
      confirmBankMatch,
      confirmSuggestion,
      undoAllocation,
      confirmDraft,
      ignoreBankPayment,
      reopenBankPayment,
      isBankPaid,
      isMolliePaid,
      invoiceVisible
    }
  }
}
</script>

<style scoped>
.invoice-grid-page {
  max-width: 100%;
  margin: 0 auto;
  padding: 2rem;
}

.page-header {
  margin-bottom: 2rem;
}

.page-header h1 {
  margin: 0 0 0.5rem 0;
  color: #333;
}

.page-header p {
  margin: 0;
  color: #666;
  font-size: 1.1rem;
}

.loading {
  text-align: center;
  padding: 3rem;
  color: #666;
  font-size: 1.1rem;
}

.error {
  background-color: #f8d7da;
  color: #721c24;
  padding: 1rem;
  border-radius: 4px;
  margin-bottom: 2rem;
  border: 1px solid #f5c6cb;
}

.period-toolbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.75rem 1rem;
  margin-top: 1rem;
  padding: 0.85rem 1rem;
  background: #f0f7ff;
  border: 1px solid #b8daff;
  border-radius: 8px;
}

.period-field {
  display: flex;
  align-items: center;
  gap: 0.4rem;
  font-size: 0.9rem;
  color: #333;
}

.period-select {
  padding: 0.35rem 0.5rem;
  border: 1px solid #ced4da;
  border-radius: 4px;
  font-size: 0.9rem;
  background: white;
}

.btn-email-month {
  padding: 0.45rem 0.85rem;
  border: 1px solid #495057;
  border-radius: 4px;
  background: white;
  color: #495057;
  font-size: 0.9rem;
  font-weight: 600;
  cursor: pointer;
}

.btn-email-month:hover:not(:disabled) {
  background: #495057;
  color: white;
}

.btn-email-month:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.btn-csv-month {
  padding: 0.45rem 0.85rem;
  border: 1px solid #1d78be;
  border-radius: 4px;
  background: white;
  color: #1d78be;
  font-size: 0.9rem;
  font-weight: 600;
  cursor: pointer;
}

.btn-csv-month:hover:not(:disabled) {
  background: #1d78be;
  color: white;
}

.btn-csv-month:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.bank-file-input {
  display: none;
}

.bank-upload-message {
  margin: 0.75rem 0 0;
  color: #333;
}

.btn-clear-bank {
  padding: 0.45rem 0.85rem;
  border: 1px solid #9b1c1c;
  border-radius: 4px;
  background: white;
  color: #9b1c1c;
  font-size: 0.9rem;
  font-weight: 600;
  cursor: pointer;
}

.btn-clear-bank:hover:not(:disabled) {
  background: #9b1c1c;
  color: white;
}

.btn-clear-bank:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.bank-clear-modal {
  width: min(32rem, 100%);
}

.bank-clear-error {
  margin: 0 0 1rem;
  color: #9b1c1c;
}

.bank-clear-actions {
  display: flex;
  justify-content: flex-end;
  gap: 0.75rem;
}

.tx-modal-backdrop {
  position: fixed;
  inset: 0;
  z-index: 40;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 1.5rem;
  background: rgba(0, 0, 0, 0.45);
}

.tx-modal {
  width: min(52rem, 100%);
  max-height: min(80vh, 40rem);
  display: flex;
  flex-direction: column;
  padding: 1rem 1.1rem 1.15rem;
  background: #fff;
  border-radius: 8px;
  box-shadow: 0 12px 40px rgba(0, 0, 0, 0.25);
}

.tx-modal-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 1rem;
}

.tx-modal-header h3 {
  margin: 0;
  font-size: 1.05rem;
}

.tx-modal-close {
  border: 1px solid #c5ced6;
  background: #fff;
  border-radius: 4px;
  padding: 0.3rem 0.7rem;
  cursor: pointer;
}

.tx-modal-summary {
  margin: 0.75rem 0;
  color: #333;
}

.email-note-modal {
  width: min(32rem, 100%);
}

.email-note-label {
  display: block;
  margin-top: 0.35rem;
  font-size: 0.85rem;
  font-weight: 600;
}

.email-note {
  width: 100%;
  box-sizing: border-box;
  margin-top: 0.35rem;
  padding: 0.55rem 0.65rem;
  border: 1px solid #c5ced6;
  border-radius: 4px;
  font: inherit;
  resize: vertical;
}

.tx-modal-table {
  overflow: auto;
}

.tx-debit {
  color: #9b1c1c;
}

.tx-duplicate {
  display: block;
  margin-top: 0.15rem;
  color: #666;
  font-size: 0.75rem;
}

.triodos-login {
  display: flex;
  align-items: center;
  gap: 1rem;
  margin-top: 0.75rem;
  padding: 0.75rem;
  background: #fff;
  border: 1px solid #d0d7de;
  border-radius: 8px;
  max-width: 36rem;
}

.triodos-login img {
  width: 180px;
  height: 180px;
}

.triodos-login p {
  margin: 0 0 0.75rem;
}

.bank-review {
  margin-top: 1rem;
  padding: 0.85rem 1rem;
  background: #fff;
  border: 1px solid #d0d7de;
  border-radius: 8px;
}

.bank-review-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 1rem;
  margin-bottom: 0.5rem;
}

.bank-review-header h3 {
  margin: 0;
  font-size: 1rem;
}

.bank-hide-small {
  display: flex;
  align-items: center;
  gap: 0.4rem;
  font-size: 0.85rem;
  color: #444;
  cursor: pointer;
}

.bank-empty {
  margin: 0;
  color: #666;
}

.bank-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.85rem;
}

.bank-table th,
.bank-table td {
  padding: 0.45rem 0.5rem;
  border-bottom: 1px solid #e9ecef;
  text-align: left;
  vertical-align: top;
}

.bank-amount {
  white-space: nowrap;
  font-weight: 600;
}

.bank-description {
  max-width: 280px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.bank-match-detail {
  margin-top: 0.25rem;
  color: #444;
}

.bank-unmatched {
  color: #856404;
}

.bank-actions {
  min-width: 11rem;
}

.bank-link-form {
  display: flex;
  flex-wrap: wrap;
  gap: 0.35rem;
  margin-top: 0.4rem;
}

.bank-link-parts {
  flex: 1 0 100%;
  display: flex;
  flex-direction: column;
  gap: 0.2rem;
  font-size: 0.8rem;
}

.bank-link-parts label {
  display: flex;
  gap: 0.35rem;
  align-items: baseline;
}

.bank-part-refund {
  color: #b45309;
}

.bank-link-form select,
.bank-amount-input {
  max-width: 12rem;
  padding: 0.25rem;
}

.bank-amount-input {
  width: 6rem;
}

.bank-left {
  font-size: 0.75rem;
  font-weight: 500;
  color: #9b2c2c;
}

.bank-allocations {
  margin: 0.35rem 0 0;
  padding-left: 1rem;
  font-size: 0.75rem;
}

.btn-bank {
  margin-right: 0.35rem;
  padding: 0.25rem 0.5rem;
  border: 1px solid #1d78be;
  border-radius: 4px;
  background: #1d78be;
  color: white;
  font-size: 0.8rem;
  cursor: pointer;
}

.btn-bank-muted {
  background: white;
  color: #495057;
  border-color: #ced4da;
}

.btn-bank:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.bank-fold {
  margin-top: 0.75rem;
}

.bank-fold li {
  margin: 0.35rem 0;
}

.bank-confirmed-payment {
  color: #444;
}

.import-help {
  margin-top: 0.75rem;
  padding: 0.75rem 1rem;
  background: #fff;
  border: 1px solid #d0d7de;
  border-radius: 8px;
  color: #333;
  font-size: 0.92rem;
}

.import-help summary {
  cursor: pointer;
  font-weight: 600;
}

.import-help ol {
  margin: 0.75rem 0 0;
  padding-left: 1.25rem;
}

.import-help li + li {
  margin-top: 0.45rem;
}

.import-help a {
  color: #1d78be;
  font-weight: 600;
}

.btn-email-invoice {
  margin-top: 0.35rem;
  width: 100%;
  padding: 0.3rem 0.4rem;
  font-size: 0.75rem;
  border: 1px solid #6c757d;
  border-radius: 4px;
  background: white;
  color: #495057;
  cursor: pointer;
}

.btn-email-invoice:hover:not(:disabled) {
  background: #495057;
  color: white;
}

.btn-email-invoice:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.mobile-email {
  margin-top: 0.5rem;
}

.admin-controls {
  background: #f8f9fa;
  border: 1px solid #dee2e6;
  border-radius: 8px;
  padding: 1.5rem;
  margin-bottom: 2rem;
}

.generation-section {
  margin-bottom: 2rem;
}

.generation-section:last-child {
  margin-bottom: 0;
}

.generation-section h3 {
  margin: 0 0 1rem 0;
  color: #333;
  font-size: 1.1rem;
}

.generate-form {
  display: flex;
  gap: 1rem;
  align-items: center;
  flex-wrap: wrap;
}

.bulk-result {
  margin-top: 1rem;
  padding: 1rem;
  background: #e9ecef;
  border-radius: 4px;
}

.bulk-result h4 {
  margin: 0 0 0.5rem 0;
  color: #333;
  font-size: 1rem;
}

.result-summary {
  display: flex;
  gap: 1rem;
  margin-bottom: 0.5rem;
  flex-wrap: wrap;
}

.result-stat {
  padding: 0.25rem 0.5rem;
  border-radius: 3px;
  font-size: 0.85rem;
  font-weight: 600;
}

.result-stat.generated {
  background: #d4edda;
  color: #155724;
}

.result-stat.skipped {
  background: #fff3cd;
  color: #856404;
}

.result-stat.errors {
  background: #f8d7da;
  color: #721c24;
}

.form-select,
.form-input {
  padding: 0.5rem;
  border: 1px solid #ced4da;
  border-radius: 4px;
  font-size: 0.9rem;
}

.amount-input {
  width: 120px;
}

.btn {
  padding: 0.5rem 1rem;
  border: none;
  border-radius: 4px;
  font-size: 0.9rem;
  font-weight: 600;
  cursor: pointer;
  transition: all 0.2s ease;
}

.btn:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.btn-primary {
  background-color: #007bff;
  color: white;
}

.btn-primary:hover:not(:disabled) {
  background-color: #0056b3;
}

.btn-secondary {
  background-color: #6c757d;
  color: white;
}

.btn-secondary:hover:not(:disabled) {
  background-color: #545b62;
}

.btn-link {
  background: none;
  color: #007bff;
  text-decoration: underline;
  border: none;
  padding: 0;
  font-size: 0.85rem;
}

.btn-link:hover {
  color: #0056b3;
  text-decoration: none;
}

.grid-wrapper {
  overflow-x: auto;
  display: inline-block;
  background: white;
  border: 1px solid #dee2e6;
  border-radius: 8px;
  box-shadow: 0 2px 4px rgba(0, 0, 0, 0.1);
}

.invoice-grid {
  width: auto;
  border-collapse: collapse;
}

.invoice-grid th,
.invoice-grid td {
  border: 1px solid #dee2e6;
  text-align: center;
  vertical-align: middle;
}

.invoice-grid th {
  background-color: #f8f9fa;
  font-weight: 600;
  color: #333;
  padding: 0.75rem 0.5rem;
  position: sticky;
  top: 0;
  z-index: 10;
}

.user-column {
  width: 100px;
  text-align: left;
  position: sticky;
  left: 0;
  background-color: #f8f9fa !important;
  z-index: 11;
}

.balance-column,
.balance-cell {
  width: 96px;
  white-space: nowrap;
  font-weight: 600;
}

.balance-due {
  color: #9b2c2c;
  background: #fde8e8;
}

.balance-credit {
  color: #155724;
}

.balance-settled {
  color: #6c757d;
}

.mobile-balance {
  margin: 0.5rem 0 0;
  font-weight: 600;
}

.month-column {
  width: 140px;
  font-size: 0.85rem;
}

.month-rate {
  font-size: 0.75rem;
  font-weight: 400;
  color: #6b7280;
  margin-top: 2px;
}

.user-row:nth-child(even) {
  background-color: #f8f9fa;
}

.user-cell {
  text-align: left;
  padding: 1rem;
  position: sticky;
  left: 0;
  background-color: inherit;
  z-index: 5;
}

.user-info {
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
}

.user-name {
  font-weight: 600;
  color: #333;
  font-size: 0.9rem;
}

.user-email {
  font-size: 0.8rem;
  color: #666;
}

.invoice-cell {
  padding: 0.5rem;
  width: 140px;
}

.invoice-cell-paid {
  background: #e9ecef;
}

.invoice-cell-paid .invoice-link,
.invoice-cell-paid .invoice-kwh,
.invoice-cell-paid .invoice-amount {
  color: #6c757d;
}

.invoice-cell-paid .invoice-link:hover {
  background-color: #dee2e6;
}

.invoice-cell-partial {
  background: #fde8e8;
}

.invoice-cell-partial .invoice-amount {
  color: #9b2c2c;
}

.invoice-content {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 0.25rem;
}

.invoice-link {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 0.25rem;
  text-decoration: none;
  color: #007bff;
  padding: 0.5rem;
  border-radius: 4px;
  transition: background-color 0.2s ease;
  width: 100%;
}

.invoice-link:hover {
  background-color: #f0f8ff;
  text-decoration: none;
}

.corrections-link {
  display: inline-flex;
  margin: 0.75rem 0 0;
  text-decoration: none;
}

.invoice-kwh,
.invoice-correction {
  font-size: 0.75rem;
  color: #6b7280;
}

.invoice-amount {
  font-size: 0.95rem;
  color: #28a745;
  font-weight: 700;
}

.no-invoice {
  color: #6c757d;
  font-size: 1.2rem;
  opacity: 0.5;
}

/* Mobile view – hidden by default, shown via media query */
.mobile-view {
  display: none;
}

@media (max-width: 768px) {
  .invoice-grid-page {
    padding: 0.75rem;
  }

  .grid-info h2 {
    font-size: 1.2rem;
    margin-bottom: 0.25rem;
  }

  .grid-info .description {
    font-size: 0.9rem;
  }

  .period-toolbar {
    flex-direction: column;
    align-items: stretch;
  }

  .btn-email-month,
  .btn-csv-month {
    width: 100%;
  }

  .import-help {
    font-size: 0.85rem;
  }

  .desktop-grid {
    display: none;
  }

  .mobile-view {
    display: block;
  }
}

.mobile-user-select {
  display: flex;
  flex-direction: column;
  gap: 0.4rem;
  margin-bottom: 1.25rem;
}

.mobile-label {
  font-weight: 600;
  color: #333;
  font-size: 0.9rem;
}

.mobile-select {
  padding: 0.65rem 0.75rem;
  border: 1px solid #ced4da;
  border-radius: 6px;
  font-size: 1rem;
  background-color: white;
  width: 100%;
}

.mobile-select:focus {
  outline: none;
  border-color: #007bff;
  box-shadow: 0 0 0 2px rgba(0, 123, 255, 0.2);
}

.mobile-month-list {
  background: white;
  border: 1px solid #dee2e6;
  border-radius: 8px;
  overflow: hidden;
  box-shadow: 0 2px 4px rgba(0, 0, 0, 0.08);
}

.mobile-month-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 0.85rem 1rem;
  border-bottom: 1px solid #f1f3f4;
}

.mobile-month-row:last-child {
  border-bottom: none;
}

.mobile-month-row-paid {
  background: #e9ecef;
}

.mobile-month-row-paid .mobile-month-name,
.mobile-month-row-paid .mobile-invoice-link,
.mobile-month-row-paid .mobile-amount {
  color: #6c757d;
  border-color: #adb5bd;
}

.mobile-month-row-paid .mobile-invoice-link:hover {
  background-color: #dee2e6;
  color: #495057;
}

.mobile-month-row-partial {
  background: #fde8e8;
}

.mobile-month-row-partial .mobile-amount {
  color: #9b2c2c;
}

.mobile-month-name {
  font-weight: 500;
  color: #333;
  font-size: 0.95rem;
}

.mobile-invoice-link {
  color: #007bff;
  text-decoration: none;
  font-weight: 600;
  font-size: 0.9rem;
  padding: 0.35rem 0.75rem;
  border: 1px solid #007bff;
  border-radius: 4px;
  transition: background-color 0.15s ease, color 0.15s ease;
}

.mobile-invoice-link:hover {
  background-color: #007bff;
  color: white;
}

.mobile-no-invoice {
  color: #adb5bd;
  font-size: 0.85rem;
}

.payment-link-area,
.invoice-actions-area {
  display: flex;
  align-items: center;
  gap: 0.3rem;
  flex-wrap: wrap;
  justify-content: center;
  margin-top: 0.25rem;
}

.mobile-payment-link-area,
.mobile-invoice-actions {
  display: flex;
  align-items: center;
  gap: 0.4rem;
  flex-shrink: 0;
}

.btn-payment-link {
  font-size: 0.7rem;
  padding: 0.2rem 0.45rem;
  border: 1px solid #6c757d;
  border-radius: 4px;
  background: white;
  color: #495057;
  cursor: pointer;
  white-space: nowrap;
  transition: background-color 0.15s ease, color 0.15s ease;
}

.btn-payment-link:hover:not(:disabled) {
  background-color: #495057;
  color: white;
}

.btn-payment-link:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.payment-status-badge {
  font-size: 0.65rem;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.03em;
  padding: 0.15rem 0.35rem;
  border-radius: 3px;
}

.payment-status-badge.paid,
.payment-status-badge.bank {
  background-color: #d4edda;
  color: #155724;
}

.payment-status-badge.partial {
  background-color: #f8d0d0;
  color: #9b2c2c;
  text-transform: none;
  letter-spacing: 0;
}

.payment-status-badge.open,
.payment-status-badge.pending {
  background-color: #fff3cd;
  color: #856404;
}

.payment-status-badge.failed,
.payment-status-badge.canceled,
.payment-status-badge.expired {
  background-color: #f8d7da;
  color: #721c24;
}

.payment-open-link {
  font-size: 0.7rem;
  color: #007bff;
  text-decoration: none;
}

.payment-open-link:hover {
  text-decoration: underline;
}
</style>
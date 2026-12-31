package com.lantanagroup.link.measureeval.configs;

import org.apache.kafka.clients.consumer.ConsumerConfig;
import org.springframework.kafka.config.ConcurrentKafkaListenerContainerFactory;
import org.springframework.kafka.config.KafkaListenerEndpoint;
import org.springframework.kafka.listener.ConcurrentMessageListenerContainer;
import org.springframework.kafka.listener.ContainerProperties;
import org.springframework.kafka.support.TopicPartitionOffset;

import java.util.Collection;

/**
 * Makes the listener of one topic read a single fixed partition instead of sharing the topic through its
 * consumer group. Listeners of other topics are unaffected.
 *
 * <p>This is done here rather than with {@code @TopicPartition} on the listener because Spring copies the
 * listener's partitions to its -Retry listener, which must keep reading every partition.</p>
 */
class PinnedPartitionContainerFactory extends ConcurrentKafkaListenerContainerFactory<String, Object> {
    private final String topic;
    private final int partition;

    PinnedPartitionContainerFactory(String topic, int partition) {
        if (partition < 0) {
            throw new IllegalArgumentException("The partition of " + topic + " must be 0 or more, but is " + partition);
        }
        this.topic = topic;
        this.partition = partition;
    }

    @Override
    protected ConcurrentMessageListenerContainer<String, Object> createContainerInstance(KafkaListenerEndpoint endpoint) {
        Collection<String> topics = endpoint.getTopics();
        if (topics == null || !topics.contains(topic)) {
            return super.createContainerInstance(endpoint);
        }
        if (topics.size() > 1) {
            throw new IllegalStateException("A listener pinned to a partition of " + topic + " cannot read other topics");
        }

        var properties = new ContainerProperties(new TopicPartitionOffset(topic, partition));
        // The group below is new the first time the service runs like this; do not skip what is already waiting.
        properties.getKafkaConsumerProperties().setProperty(ConsumerConfig.AUTO_OFFSET_RESET_CONFIG, "earliest");
        return new ConcurrentMessageListenerContainer<>(getConsumerFactory(), properties);
    }

    /**
     * Gives the pinned container a consumer group of its own. Kafka refuses offset commits from a fixed-partition
     * consumer while its group has subscribed members, and the service's other listeners are such members.
     */
    @Override
    protected void initializeContainer(ConcurrentMessageListenerContainer<String, Object> container,
                                       KafkaListenerEndpoint endpoint) {
        super.initializeContainer(container, endpoint);
        // Only now: the call above copies the factory's container properties, group included, over the container's.
        var properties = container.getContainerProperties();
        if (properties.getTopicPartitions() != null) {
            var sharedGroup = getConsumerFactory().getConfigurationProperties().get(ConsumerConfig.GROUP_ID_CONFIG);
            properties.setGroupId(sharedGroup + "-" + topic + "-" + partition);
        }
    }
}
